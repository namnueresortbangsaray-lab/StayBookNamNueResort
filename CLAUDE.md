# CLAUDE.md — Stay Book (StayBook)

Staff web app for น้ำเหนือรีสอร์ท บางเสร่: room board, bookings (stays), check-in/out with inspection, guests,
attachments, analytics, CSV. UI is Thai. ASP.NET Core MVC on .NET 10.

Knowledge: @Docs/ARCHITECTURE.md · @Docs/API.md · @Docs/DOTNET_MIGRATION_PLAN.md (deviations, assumptions) ·
@Docs/PROJECT_KNOWLEDGE.md (behaviour of v1, the source of truth for business rules) · `tests/baseline/` (recorded v1 HTTP behaviour).
"v1" = the previous implementation (git tag `php-original`).

## Stack
ASP.NET Core MVC .NET 10, C# 13, EF Core 10 on SQLite or PostgreSQL/Supabase (`Database:Provider`, D-31), Identity cookie auth with a
custom user store, Razor, Tailwind CLI + esbuild, vanilla JS modules, Serilog, xUnit, Docker (Kestrel; Nginx in prod).
Display TZ Asia/Bangkok, store UTC.

## Layout
| Path | Contents |
|---|---|
One project, `StayBook.csproj` at the repository root (namespaces `StayBook.<Folder>`, assembly `StayBook.dll`), plus
`tests/StayBook.Tests`; `StayBook.sln` holds both (pass it to `dotnet build/test/format`: the root has two project files).

| Path | Contents |
|---|---|
| `Context/` | `AppDbContext` (+ `PostgresAppDbContext`), `Configurations/`, `Conversions/`, `Interceptors/`, provider options/settings, `DbErrors`, `StoreFunctions`, search, design-time factories |
| `Data/` | `Migrations/` (EF, SQLite) + `Migrations/Postgres/`, `Seed/`, `Transfer/` (import/transfer writer), `Legacy/` (v1 reader), `Maintenance/` (backup, SQLite export) |
| `Models/` | `Entities/`, `Dtos/`, `ViewModels/` |
| `Helpers/` | `Authorization/`, `Cli/`, `Extensions/` (DI, pipeline), `Http/`, `Identity/`, `Middleware/`, `Options/`, `Storage/`, `TagHelpers/` |
| `Controllers/` (+ `Api/V1`), `Services/` (+ `Validation`, `Errors`), `Views/`, `Resources/` (.resx) | MVC and domain services |
| `Scripts/`, `Styles/`, `build/`, `build.mjs`, `package.json`, `wwwroot/` | Front end (built into `wwwroot/css`, `js`, `fonts`, `icons.svg`, git-ignored) |
| `tests/StayBook.Tests` | `Unit/`, `Data/` (SQLite + PostgreSQL via Testcontainers), `Integration/` (WAF + baseline contract, SQLite); `tests/baseline`, `tests/smoke`, `tests/ui` |
| `Docs/`, `DESIGN.md` | Architecture, API, deployment, Supabase, Railway, migration history; design system |
| `Dockerfile`, `nginx/`, `docker-compose*.yml`, `railway.json` | Images and hosting; dev/prod compose |

## Commands
- Run: `cp .env.example .env && docker compose up -d --build` → http://localhost:8080 (admin@staybook.local / ChangeMe123!)
- Local: `npm ci && npm run build && dotnet run --project StayBook.csproj`
- Build/format/test: `dotnet build StayBook.sln -c Release` · `dotnet format StayBook.sln --verify-no-changes` · `dotnet test StayBook.sln` (needs Node for the contract test)
- Migrations: `make migrations-add NAME=X` (= `dotnet ef migrations add X` twice: `--context AppDbContext --output-dir Data/Migrations`
  and `--context PostgresAppDbContext --output-dir Data/Migrations/Postgres`)
- CLI (in container): `dotnet StayBook.dll migrate|seed|user:create|db:backup|db:transfer|import:php`; Makefile wraps them
- Supabase: `Docs/SUPABASE.md`; `make transfer` copies SQLite → PostgreSQL (`db:transfer --from=sqlite --to=postgres --truncate`)
- Baseline replay: `BASE_URL=http://localhost:8080 BASELINE_OUT=replay node tests/baseline/capture.mjs && node tests/baseline/compare.mjs`

## Hard rules
- Controllers thin; only `Context/`, `Data/` and `Services/` touch `AppDbContext`; no repository wrapper.
- Two providers (D-31, reverses D-28): `Database:Provider` = `sqlite` or `postgres`; only `Context/` (options, model
  differences in `AppDbContext`) and DI branch on it. Services take `AppDbContext`; on PostgreSQL it is a
  `PostgresAppDbContext` (own migrations). Every PostgreSQL table gets RLS enabled with no policies in its migration;
  never use Supabase's service-role or anon keys. Supabase credentials only in `.env`, never typed by an agent.
- Namespaces follow folders (`StayBook.Helpers.Storage` in `Helpers/Storage/`); new code goes into the matching folder.
- Parameterized queries only; never `Html.Raw` on user data; scripts only with the CSP nonce; uploads never under `wwwroot`.
- API contract (paths, statuses, Thai messages, snake_case JSON and field order, envelope) must keep matching `tests/baseline/`;
  intended differences go into `tests/baseline/deviations.json` and the deviation table.
- Audit every create/update/delete/check_in/check_out; no personal data in logs.
- Staff accounts (D-25): `UserService` only; never delete users (deactivate), keep the self-lockout and last-admin guards,
  give a new security stamp on password/role/email/status changes, never put hashes or stamps in DTOs or audit rows.
  Keep `OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync` in the cookie events.
- ID card photos (D-26) are personal data: only through `IdPhotoService`, never in `attachments`, the snapshot, logs
  or audit JSON (audit holds size and type only); keep `no-store`, the retention purge and deletion with booking/room.
- Guest satisfaction feedback is never recorded by staff (D-24). Guests answer once through a sealed per-booking link
  (D-30, `GuestFeedbackService`, public `/feedback/{token}`): keep that page free of guest names and phones, keep
  `[AllowAnonymous]` only on `GuestFeedbackController`, and never add a staff endpoint that writes `feedbacks`.
- `TreatWarningsAsErrors`, code style enforced in build, `dotnet format` clean. One type per file, file-scoped namespaces.
- Every model change needs a migration in `Data/Migrations` and `Data/Migrations/Postgres` (a test per provider fails
  otherwise); never rename existing migration ids.
- Rooms store zone/type names; `room_zones` / `room_types` only define the choices. Keep them in step through
  `RoomCategoryService` (rename cascades, delete guard) and `RoomCategorySync`, never by editing rooms or lists alone.
- Never commit secrets, `.env`, SQLite files, uploads.

## Gotchas
- EF SQLite stores `Guid` uppercase by default → `LowercaseGuidConverter`; timestamps are TEXT `yyyy-MM-ddTHH:mm:ss+00:00` (`UtcTimestampConverter`).
  PostgreSQL uses native uuid/timestamptz/date/boolean, `jsonb` audit JSON, `C` collation on text (same sort as SQLite)
  and an identity column `stays.rowid` in place of SQLite's implicit rowid (`StoreFunctions.RowId`).
- Supabase: use the Session pooler (IPv4, `postgres.<ref>` user); the direct host is IPv6-only and Docker cannot reach it.
  Run `db:transfer --truncate` before the app first starts on an empty Supabase, or the seeder's demo rows conflict.
- Input coercion is deliberately loose (`Coerce`, `RequestInput`): `"650.50"`, `"on"`, `(int)"3x"`; don't swap in strict model binding.
- Antiforgery tokens are user-bound: re-read the `csrf-token` meta after sign-in. Forms with a literal `action` need `asp-antiforgery="true"`.
- Config is read while building services, so integration tests pass settings via environment variables (one test collection).
- Git on Windows ignores case: ignore rules must be anchored (`/storage/`); an unanchored `storage/` hid `Helpers/Storage`
  from git until 2026-11-18. Check new folders with `git check-ignore -v <path>`.
- Git Bash rewrites `/app/...` paths in `docker compose exec` args: prefix with `MSYS_NO_PATHCONV=1`.
- The image entrypoint is `dotnet StayBook.dll`: `docker compose run web db:transfer …` (not `run web dotnet StayBook.dll …`,
  which starts a second web app); `exec web dotnet StayBook.dll …` is right for a running container.
- Volumes from v1 belong to uid 82; `storage-init` chowns them for uid 1654 on every start.

## UI / Design system
Read @DESIGN.md before touching views, `Styles/` or `Scripts/`. In short:
- Colours only through token utilities (`bg-surface`, `text-ink-muted`, `tone-*`); the Tailwind palette is replaced, so
  `gray-500` etc. do not exist. New colour pairs go into `build/check-contrast.mjs` (the build fails below AA).
- Dark mode = `data-theme` on `<html>` (cookie + `_ThemeBoot` head script, nonce'd, before the stylesheet). Dark
  tokens are `@media screen` only, so print stays light. Avoid `dark:` variants unless a token cannot express it.
- All UI text via resx (`@T["ui.x"]` / `t('ui.x')`), Lucide icons via `<icon name>` / `icon()` + `icon-set.js`.
- Keep `id`, `name`, `data-action`, `data-id` stable (JS and the baseline contract depend on them).
- `.tone-*` sit outside `@layer` on purpose (runtime class names would be purged).
- Build helpers live in `build/`, not `scripts/`: on Windows `scripts` collides with `Scripts` in Docker contexts.
- Breakpoints: phone < 640 (`sm`), iPad 640–1279 (icon rail, `tabletHide` columns), desktop ≥ 1280. Touch targets
  44px on coarse pointers, inputs 16px below 1280px. The `theme-color` hex lives only on the meta tag in `_Layout`.
- Layering only through the named `z-*` scale and motion only through `--motion-*` / `--ease-out` tokens. Field errors
  stay inline (plus the error summary), never in toasts. `#splash` and `#loading` are contract ids.
- Verify with `node tests/ui/a11y.mjs` (axe + responsive sweep must exit 0) and `node tests/ui/screenshots.mjs`, and
  look at both themes at 390/768/1024/1440.

## Status
All phases done (migration from v1 completed 2026-10-30): 96 tests green on SQLite + PostgreSQL, baseline contract
matches, Docker stack healthy, local installation upgraded and v1 data imported.
UI redesign + dark mode done 2026-10-31 on branch `ui-redesign`; blue/white theme and phone/iPad layouts on branch
`ui-blue-responsive` (2026-10-31): contrast gate passes in both themes, axe-core 0 violations and responsive sweep 0
issues. ui-ux-pro-max review (2026-10-31): 16 findings, 14 fixed, 2 deferred (`Docs/design/SKILL_AUDIT.md`);
screenshots in `Docs/design/after-skill/`.
Zones and room types (branch `room-categories`, 2026-10-31): managed lists with room defaults, room form selects;
D-23 in the migration plan.
ID card photos (branch `id-photos`, 2026-11-01): optional photo in the booking form, shrunk in the browser to
WebP ≤ 1600 px (a 6 MB phone photo ≈ 30–300 KB), private storage, purged 90 days after check-out; D-26.
Font Prompt (branch `font-prompt`, 2026-11-01). Booking channels (branch `booking-channels`, 2026-11-02): optional
`booking_channel` on stays, fixed list in `BookingChannels`, reports breakdown; D-27. New stay columns must be appended
to `StayDto`, added to `ADDED_KEYS` in `tests/baseline/compare.mjs` and left out of `DataSet.ReadV1StaysAsync`.
Restructure (2026-11-18): one `StayBook` project at the root (layout above), PostgreSQL/Supabase removed (D-28),
Railway config (`railway.json`, `Docs/RAILWAY.md`); 105 tests green.
Stay order (2026-11-18): ties on `check_in_date, created_at` break by insertion order (`StoreFunctions.RowId`).
Guest feedback (2026-11-18, D-30): link + QR per checked-out booking, public form, reports card; 111 tests green. Repo: github.com/namnueresortbangsaray-lab/StayBookNamNueResort.
Supabase (2026-11-25, D-31): PostgreSQL provider back; the live stack on port 8080 runs on the resort's Supabase project
(Session pooler, ap-northeast-1) with all v1/SQLite data moved by `db:transfer`; SQLite file kept untouched for rollback;
149 tests green on SQLite + PostgreSQL. The database password was once pasted into a chat: reset it in Supabase.
Company receipt (2026-11-26): `/receipt` (booking ability), the resort's Word ใบเสร็จรับเงิน rebuilt at its measured
positions in Sarabun sized like TH SarabunPSK, one copy on the top half of an A4 sheet, filled from a booking, printed in the
browser and not stored; 150 tests green.
Arrival alerts (2026-11-29): top-bar bell with bookings checking in today to 3 days ahead and what to prepare, optional
browser pop-ups (https only), dashboard refresh every 10 minutes; client-side from the snapshot, no API change.
Room board (2026-12-01): summary banner (free / in use / total), "ว่าง x / y" per zone, rooms as status-icon tiles,
three per row on phones (as the owner's phone mock-up). Theme: one light/dark icon button (no "System" choice).
Phone tab bar: Bookings in the middle as a raised round button (`.tab-center`); "งานวันนี้" icon is a clipboard list.
Owner requests (2026-12-01): ID card panel with camera or photo-library pickers; typed pet when "อื่น ๆ"; phone menu with
sign-out last and confirmed; booking summary dialog (calendar bars, room tiles, menus); guest feedback page with QR
codes; receipt leaves "ได้รับเงินจาก" blank; plainer login copy without the sample address (D-32).

Tell us (2026-12-01): "บอกเราหน่อย" page and `suggestions` table (migration `AddSuggestions`, both providers, RLS on):
staff send ideas or problems, admins read all and mark them read or done; nav badge and bell (with a pop-up) for new messages; 151 tests green.

Room QR codes (2026-12-02, D-34): `/feedback-qr` prints one code per room; `/feedback/room/{token}` answers for the
booking staying in that room (in-house, arriving today, or checked out today/yesterday), stored in `feedbacks`.

Deposit (2026-12-02): one-tap "รับมัดจำแล้ว" (`POST /api/v1/stays/{id}/deposit-paid`) in booking menus, the summary,
the Today deposits list and the bell, with a confirmation.

Guest page (2026-12-02, D-35): always white/blue, star ratings, optional nickname (`feedbacks.nickname`), answer window
3 days (`Feedback__LinkDays`; no limit since D-36), Facebook/TikTok buttons after answering (`Feedback__FacebookUrl`, `Feedback__TikTokUrl`);
no emoji anywhere (`Coerce.StripEmoji` server side, `Scripts/core/no-emoji.js` in the browser).

Logo (2026-12-02): the banner logo is gone; the white logo on a blue chip (`_Logo`) in the sidebar and error page, large on the
login page (blue band on phones, left half on desktop) and on the guest page.

Feedback again (2026-12-03, D-36): "อยากกลับมาพักอีกไหม" optional (nullable `would_return`, migration
`MakeWouldReturnOptional`), guests re-answer any time (`?again=1`, the answer is replaced), links never expire,
real Facebook/TikTok marks (TikTok button in `ink`). Theme lock fix: `data-theme-lock` is "true"/"false" (Razor rendered
a null value as an empty attribute, which locked every page).

Test-data wipe (2026-12-05, D-37): with `Maintenance__AllowWipe=true` admins see "ล้างข้อมูล Booking และลูกค้า" on the
staff accounts page (`DataWipeService`, type `ล้างข้อมูล`): bookings, guests and their children go; rooms, users,
suggestions and audit stay. Off by default and on the live site; the owner wants it removed before real use.

Today page (2026-12-05): "ต้องแก้สถานะ" card for overdue check-outs and missed check-ins, prep counts and flags on arrivals,
balance due on departures, "ห้องว่างคืนนี้" with prices and a Book button; client-side from the snapshot, no API change.

Short stays (2026-12-06, D-38): booking form switch "ค้างคืน / พักชั่วคราว"; a short stay is one day from a start time
for `ShortStay__Hours` (2) at `ShortStay__PriceBaht` (200, editable), "ต่อเวลา" adds hours and a typed extra charge
(`POST /api/v1/stays/{id}/extend-time`); migration `AddShortStays` (both providers); clashes by time with other short
stays and with overnight stays covering the whole day; 162 tests green. Then: switch renamed "ประเภทการเข้าพัก" with two large
choices, "ตอนนี้" time button, quick +1/+2/+3 hours with a preview, "พักชั่วคราววันนี้" card on Today (short stays leave the
arrivals/departures lists), short-stay figures in Reports.

User guide (2026-12-07): nav "คู่มือการใช้งาน" and a top-bar `?` (opens the current page's topic); `#page-help` from
`Views/Dashboard/_Manual.cshtml`, 16 topics with numbered steps and sample controls built from the real classes and
resx labels (`span.help-fake`, cannot be pressed); text in `ui.help.*`; included in `tests/ui/a11y.mjs`.

## Next steps
- Optional: concurrency tokens if staff report conflicting edits; off-site copies of the daily backups.

## Blockers
- No Python on this machine: the Thai worksheet .docx was not regenerated (assumption A8), and the ui-ux-pro-max
  skill's `search.py` / `--design-system` generator cannot run. Its CSV data was read directly instead
  (`Docs/design/SKILL_DESIGN_SYSTEM.md`). Installing Python 3 enables both; nothing was installed.
