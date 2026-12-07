# Architecture

## Solution

One ASP.NET Core project at the repository root (`StayBook.csproj`, assembly `StayBook.dll`, namespaces follow folders)
and one test project; `StayBook.sln` holds both.

```
Context/        AppDbContext (+ PostgresAppDbContext), configurations, converters, interceptors, provider options, design-time factories
Data/           Migrations (SQLite; Postgres/ for PostgreSQL), Seed, Transfer (import/transfer writer), Legacy (v1 reader), Maintenance (backup, export)
Models/         Entities, Dtos, ViewModels
Helpers/        Authorization, Cli, Extensions (DI and pipeline), Http, Identity, Middleware, Options, Storage, TagHelpers
Controllers/    MVC + Api/V1          Services/   domain services, Validation, Errors
Views/ Resources/ Scripts/ Styles/ build/ wwwroot/    Razor, .resx, front-end sources and output
tests/StayBook.Tests   unit, data (SQLite + PostgreSQL), integration, baseline contract
tests/baseline         recorded HTTP behaviour of v1, replay + compare scripts
tests/smoke, tests/ui  curl/jq end-to-end test; axe-core and screenshot scripts
Docs/  DESIGN.md       documentation; design system
```

Until 2026-11-18 the code was split into Web, Data and two migrations projects (one per database provider). With
PostgreSQL removed (D-28) one migrations set remains, so everything lives in one project (D-29).

## Request pipeline

```
Kestrel (behind Nginx in production)
 → ForwardedHeaders → Serilog request log → ExceptionHandler → HSTS (prod) → SecurityHeaders (CSP nonce)
 → StatusCodePages (re-execute /errors/{code}) → ResponseCompression → HttpMethodOverride (_method)
 → StaticFiles → Routing → RequestLocalization (th-TH) → Authentication → Authorization (fallback: signed in)
 → RateLimiter → MVC: AutoValidateAntiforgeryToken (419) → RequireAbility (403) → controller → service → DbContext
```

Controllers are thin: they read the request (`RequestInput` keeps v1's loose JSON/form coercion), call one service and
return the JSON envelope (`ApiResults`) or a view. `ApiExceptionFilter` maps `ValidationException` (422),
`NotFoundException` (404) and duplicate-key `DbUpdateException` (409) to envelopes. Unknown routes fall back to a 404
endpoint, so they never trigger a login redirect.

## Domain services

| Service | Responsibility |
|---|---|
| `ResortQueries` | Read models with v1 shape and ordering (rooms, joined stays, guest summaries, attachments) |
| `StayService` | Create/edit with validation, capacity, pet and overlap rules, guest lookup by phone, pricing; short stays (one day, by time, extended by the hour: `ExtendShortStayAsync`, `ShortStay__*`); check-in; checkout with inspection; delete |
| `RoomService`, `GuestService` | Room CRUD with cascade delete; guest profile update |
| `UserService` | Staff accounts: create/edit/deactivate (never delete), admin password reset (lifts lockout), own password change; self-lockout and last-admin guards; new security stamp on sign-in-relevant changes |
| `RoomCategoryService` | Zone and room-type lists (`room_zones`, `room_types`): rename cascades to rooms, delete only when unused, room defaults per type; `RoomCategorySync` (Data) fills the lists from rooms after migrate, seed and `import:php` |
| `SnapshotService` | Date-range validation and analytics |
| `PriceCalculator`, `CsvWriter` | Pricing rules; CSV with BOM, formula guard and v1 quoting |
| `UploadService` + `IFileStorage` | Signature sniffing, size limit, random names, private storage |
| `IdPhotoService` + `IdPhotoRetentionService` | One ID card photo per booking (`stay_id_photos`, private storage); removed with the booking or room; a hosted job purges photos 90 days after check-out at start-up and daily |
| `GuestFeedbackService` | Guest feedback (D-30): sealed per-booking link and QR code, printable per-room QR codes (`/feedback-qr`, answers go to the booking in the room), the public form (`GuestFeedbackController`, one answer, `Feedback__LinkDays` after check-out), summary for the reports page |
| `ReceiptService` | Starting values for the printable company receipt (`/receipt`, `ReceiptsController`): room, nights, dates and net amount of a booking (the payer is written by staff); the receipt itself is filled in and printed in the browser (`Scripts/receipt.js`) and never stored |
| `DataWipeService` | Test installations only (`Maintenance__AllowWipe`, default off; 404 otherwise): deletes every booking and guest with inspections, feedback, attachments and ID card photos (rows, then files), sets rooms vacant, keeps rooms, lists, users, suggestions and audit; the admin types `ล้างข้อมูล`; audited as `delete` on `all_bookings` |
| `SuggestionService` | "บอกเราหน่อย" (`suggestions`): staff send ideas or problems (`idea` / `bug`); everyone lists their own, admins list all and set `new` / `read` / `done`; audited as `suggestion`. Not guest feedback |
| `AuditService` | `audit_logs` rows with before/after JSON for create, update, delete, check_in, check_out; `RecordSystemAsync` for jobs (no user, IP `system`) |

## Data

One EF Core model on SQLite or PostgreSQL/Supabase (`Database:Provider`, D-31; `Context/AppDbContextOptions` is the only
place that picks the provider). On PostgreSQL the context is `PostgresAppDbContext`, a subclass whose only purpose is to
keep its migrations (`Data/Migrations/Postgres`) apart from the SQLite ones (`Data/Migrations`) in the same assembly;
services still depend on `AppDbContext`. Tables, columns, CHECK constraints and indexes keep the v1 schema. On SQLite
GUIDs are lowercase TEXT and timestamps UTC TEXT (`…+00:00`) via value converters; on PostgreSQL they are native
`uuid`/`timestamptz`/`date`/`boolean`, audit JSON is `jsonb`, text columns use the `C` collation (code-point order and
ASCII-only `lower()`, as on SQLite), and every table has row level security on with no policies, so Supabase's Data API
roles see nothing while the app (table owner) is unaffected. `db:transfer` copies all rows between the providers;
`db:backup` on PostgreSQL exports into a SQLite file (`SqliteExport`). See `Docs/SUPABASE.md`.
Interceptors set `created_at`/`updated_at` and SQLite pragmas (foreign keys, WAL, 5 s busy timeout). `deleted_at` is a
global query filter; deletes are physical, as before. Search uses `lower(col) LIKE lower(@p)` (`StaySearchExtensions`).
Stays are listed `check_in_date DESC, created_at DESC, rowid ASC` (snapshot, search, guest detail, CSV). `created_at`
has second precision, so bookings saved in the same second tie; v1 returned those in insertion order, which the SQLite
`rowid` reproduces. `StoreFunctions.RowId(s.Id)` translates to the table's implicit `rowid` column on SQLite (read-only,
not in the model, no migration) and to the identity column `stays.rowid` on PostgreSQL (only in that model; transfers
insert stays one at a time in rowid order, so the order carries over); guest summaries pick their first stay by `created_at, rowid` the same way. `VACUUM` may
renumber rowids but keeps their order. Whether two bookings tie depends on timing, so `tests/baseline/compare.mjs`
compares stays that share a check-in date as a set and checks the replay's own order against the rule.

## Security

- Identity cookie auth (HttpOnly, SameSite=Lax, Secure over HTTPS, sliding 120 min) with a custom store over `users`;
  roles come from `users.role`. bcrypt hashes from v1 verify and are re-hashed on sign-in. `SecurityStampValidator`
  re-checks sessions every `Auth__SessionCheckSeconds`, so password, role, email or status changes end other sessions.
- Staff accounts are managed in the app (`UserService`, `manage_users` = admin): create, edit, deactivate, reset password;
  everyone changes their own password. Password rule: minimum length only (`Auth__PasswordMinLength`, default 10).
- Per-IP failed-login throttle (5 in 15 min) plus Identity lockout; rate limits on login and writes.
- Antiforgery on every non-GET request (`X-CSRF-Token` header / `_token` field).
- The only anonymous pages are `/login`, the error pages and the guest feedback forms `/feedback/{token}` and
  `/feedback/room/{token}` (from the printed room QR codes), whose tokens are the booking or room id sealed with Data Protection; that page shows no guest name or phone and its posts are rate-limited.
- Ability policies: `admin` everything, `front_desk` everything but user management, `housekeeping` view/checkout/upload.
- CSP with a per-request script nonce, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`.
- Uploads outside `wwwroot`, delivered only by `FilesController` after authorization, with `nosniff`. ID card photos
  are shrunk in the browser (`Scripts/core/image.js`), served with `no-store`, and purged after the retention period.

## Front end

Razor renders the login page and the dashboard shell; `Scripts/app.js` (bundled by esbuild) loads `/api/v1/snapshot`
and renders the six sections; the top-bar bell (`Scripts/arrival-alerts.js`) lists bookings checking in within three days
and can raise browser notifications, from the same snapshot (no extra endpoint). The user guide (`#page-help`) is static Razor
(`Views/Dashboard/_Manual.cshtml`) with resx text; the top-bar `?` opens the topic of the current page. Tailwind compiles `Styles/app.css` against `Views/**/*.cshtml` and `Scripts/**/*.js`.
Assets are cache-busted with `asp-append-version`.
