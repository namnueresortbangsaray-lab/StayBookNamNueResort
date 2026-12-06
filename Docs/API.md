# JSON API v1

All endpoints require a signed-in session (Identity cookie). State-changing requests also need the antiforgery token in
the `X-CSRF-Token` header (or `_token` form field); the token is in the page's `csrf-token` meta tag and must be re-read
after signing in. In Development the OpenAPI document is at `/openapi/v1.json` and Swagger UI at `/swagger`.

Every JSON response uses the same envelope (keys are snake_case, Thai text is not escaped):

```json
{"success":true,"data":{},"message":"บันทึกเรียบร้อย","errors":{}}
```

`success` is `status < 400`; `errors` maps a field name to one message.

| Status | When | Message |
|---|---|---|
| 200 | success (all writes too) | `บันทึกเรียบร้อย`, `โหลดข้อมูลแล้ว`, `โหลดรายการแล้ว` |
| 401 | not signed in | `กรุณาเข้าสู่ระบบ` |
| 403 | role lacks the ability | `ไม่มีสิทธิ์ดำเนินการ` |
| 404 | unknown id or route | e.g. `ไม่พบ Booking`, `ไม่พบหน้าที่ต้องการ` |
| 409 | duplicate (room name, guest phone) | `ข้อมูลนี้มีอยู่ในระบบแล้ว` |
| 413 | request larger than 6 MB | `ไฟล์มีขนาดไม่ถูกต้องหรือใหญ่เกินกำหนด` |
| 419 | missing/invalid antiforgery token | `เซสชันหมดอายุ กรุณาลองใหม่` |
| 422 | validation | `ข้อมูลไม่ถูกต้อง` + `errors` |
| 429 | rate limit | `คำขอมากเกินไป กรุณาลองใหม่ภายหลัง` |
| 500 | unexpected | `ระบบไม่สามารถบันทึกข้อมูลได้` (writes) / `ระบบขัดข้อง กรุณาลองใหม่` |

Checks run in this order: 401 → 419 → 403 → 422/404/409.

| Method | Path | Ability | Purpose |
|---|---|---|---|
| GET | `/api/v1/snapshot?start=&end=` | any | Rooms, stays, guests (with lifetime stats), attachments, analytics for the range (default: current month, max 366 days), `today` |
| GET | `/api/v1/stays?search=&status=` | any | Case-insensitive search over guest name, phone, room, zone, note; `status` 0/1/2 |
| POST | `/api/v1/rooms` | manage_rooms | Create room |
| PUT / DELETE | `/api/v1/rooms/{id}` | manage_rooms | Update / delete room (deletes its bookings) |
| PUT | `/api/v1/guests/{id}` | edit_guest | Update guest profile |
| POST | `/api/v1/stays` | booking | Create booking; links or creates the guest by phone; returns `price_breakdown` |
| PUT / DELETE | `/api/v1/stays/{id}` | booking | Edit/extend or delete booking |
| POST | `/api/v1/stays/{id}/extend-time` | booking | Short stays only ("ต่อเวลา"): `hours` (1–24, default 1) and `fee` (baht, ≥ 0) are added to the stay and its net total; 422 `{stay_mode: ต่อเวลาได้เฉพาะการพักชั่วคราว}` for an overnight stay, `{hours: ห้องนี้มีการพักชั่วคราวทับซ้อนในช่วงเวลาที่เลือก}` when the new end runs into another short stay; audited as `update` |
| POST | `/api/v1/stays/{id}/deposit-paid` | booking | Mark the deposit as received ("รับมัดจำแล้ว"); 422 `{deposit_amount: Booking นี้ยังไม่ได้กำหนดเงินมัดจำ}` without a deposit; audited as `update` |
| POST | `/api/v1/stays/{id}/check-in` | booking | Check in (requires `id_verified`, no overlap) |
| POST | `/api/v1/stays/{id}/checkout` | checkout | Inspection + check out atomically |
| POST | `/api/v1/stays/{id}/attachments` | upload | Multipart `file`: JPEG, PNG, WebP or PDF ≤ 5 MB |
| GET | `/api/v1/reports/bookings.csv?start=&end=` | any | UTF-8 CSV with BOM (all bookings; the range is validated) |
| GET | `/api/v1/room-categories` | any | `{zones, types}` in sort order, each with `room_count`; types carry room defaults (`price_satang`, `base_guests`, `max_guests`, `extra_guest_fee_satang`, `is_pet_friendly`) |
| POST | `/api/v1/room-zones` | manage_rooms | Create zone: `name` (`กรุณากรอกชื่อโซน`), `sort_order` |
| PUT / DELETE | `/api/v1/room-zones/{id}` | manage_rooms | Rename (rooms in the zone follow) / delete (422 `{name: มีห้องพักใช้โซนนี้อยู่ N ห้อง}` while used) |
| POST | `/api/v1/room-types` | manage_rooms | Create type: `name` (`กรุณากรอกชื่อประเภทห้อง`) plus the room price and guest fields and rules |
| PUT / DELETE | `/api/v1/room-types/{id}` | manage_rooms | Update or rename (rooms of the type follow; their prices do not change) / delete (422 while used) |
| GET | `/files/{id}` | any (signed in) | Download an attachment |
| GET | `/api/v1/id-photos` | any | Bookings that have an ID card photo: `stay_id, size_bytes, created_at, delete_after` (`delete_after` = check-out date + retention, once checked out) |
| POST | `/api/v1/stays/{id}/id-photo` | booking | Multipart `file`: JPEG, PNG or WebP ≤ 2 MB (the dashboard shrinks it to WebP ≤ 1600 px first); replaces an existing photo |
| DELETE | `/api/v1/stays/{id}/id-photo` | booking | Remove the photo (404 `ไม่พบรูปบัตร`) |
| GET | `/files/id-photo/{stayId}` | any (signed in) | The photo, inline, `Cache-Control: no-store` |
| GET | `/api/v1/users` | manage_users | Staff accounts: `id, name, email, role, active, locked_until, created_at, updated_at` (never hashes or stamps) |
| POST | `/api/v1/users` | manage_users | Create: `name` (≥ 2), `email`, `role` (`admin`/`front_desk`/`housekeeping`), `password`, `confirm_password` |
| PUT | `/api/v1/users/{id}` | manage_users | Update `name, email, role, active` (accounts are deactivated, never deleted) |
| POST | `/api/v1/users/{id}/password` | manage_users | Set a new password (`password`, `confirm_password`); also lifts a sign-in lockout |
| POST | `/api/v1/account/password` | any (signed in) | Change own password: `current_password`, `password`, `confirm_password` |
| GET | `/api/v1/stays/{id}/feedback-link` | checkout | Guest feedback link for a checked-out booking: `stay_id, url, qr_png, submitted` (`qr_png` is a PNG data URI; links never expire, `expires_on` was dropped 2026-12-03); 422 before check-out |
| GET | `/api/v1/feedback?start=&end=` | any | Guest answers for bookings that start in the range (validated like the snapshot): counts, averages, `items` newest first |
| GET / POST | `/feedback/{token}` | none (public) | Guest feedback page (HTML form, antiforgery `_token`); 404 for an unknown link |
| GET / POST | `/feedback/room/{token}` | none (public) | The same form from a room's printed QR code: the answer belongs to the booking staying in that room (checked in; else booked with dates covering today; else checked out today or yesterday); "no stay right now" when there is none; 404 for an unknown code |
| GET | `/feedback-qr` | checkout | Printable sheet with one QR code per room (HTML, four per A4 page) |
| GET | `/api/v1/suggestions` | any | "บอกเราหน่อย" messages: `id, kind, message, status, user_id, user_name, created_at, updated_at`, newest first; admins get everyone's, others their own |
| POST | `/api/v1/suggestions` | any | Send a message: `kind` (`idea` or `bug`, `กรุณาเลือกประเภทข้อความ`), `message` (1–2000 characters, `กรุณาพิมพ์ข้อความ`) |
| PUT | `/api/v1/suggestions/{id}` | manage_users | Set `status`: `new`, `read` or `done` (404 `ไม่พบข้อความ`) |
| POST | `/api/v1/maintenance/wipe-bookings` | manage_users | Test installations only: 404 unless `Maintenance__AllowWipe=true`. Body `confirm` must be `ล้างข้อมูล` (422 `{confirm: พิมพ์คำว่า ล้างข้อมูล เพื่อยืนยัน}`); deletes every booking and guest with their inspections, feedback, attachments and ID card photos, sets rooms vacant; returns `stays, guests, feedbacks, attachments, id_photos` counts; audited as `delete` on `all_bookings` |
| GET | `/receipt?stay=` | booking | Receipt page (ใบเสร็จรับเงิน, HTML): a form beside a preview of the half-A4 receipt, filled from the booking when `stay` is a known id (payment for, dates, amount; "ได้รับเงินจาก" is left for staff to write; otherwise blank); printed in the browser, nothing stored, `Cache-Control: no-store` |

ID card photos are deleted automatically `IdPhotos__RetentionDays` (90) days after check-out, and with their booking or room.

Abilities: `admin` all; `front_desk` all except user management; `housekeeping` view, checkout, upload.

## Input

Bodies are JSON objects (or form fields). Values are coerced like v1: numbers may be strings (`"650.50"`), booleans
accept `true`, `1`, `"on"`, `"yes"`. Money inputs are decimal baht (`price`, `extra_guest_fee`, `deposit_amount`,
`discount_amount`); responses expose integer `*_satang`. Dates are `YYYY-MM-DD`. Stay status: `0` booked, `1` checked
in, `2` checked out. Checkout takes `key_returned`, `room_clean`, `equipment_complete`, `no_damage`, `minibar_checked`
and requires `inspection_note` when `no_damage` is false.

Staff do not record guest feedback (deviation D-24): `POST /api/v1/stays/{id}/feedback` was removed and answers 404.
Guests answer themselves through a link (D-30, below). Stored feedback is returned as `feedback_rating` on stays and
`average_feedback` in the snapshot analytics.

## Output

Timestamps are UTC `YYYY-MM-DDTHH:MM:SS+00:00`. Field names and order follow the recorded v1 responses in
`tests/baseline/cases/`, which the contract test replays.

## Zones and room types (added after v1)

Rooms still store `zone` and `type` as text, so `/api/v1/rooms`, the snapshot and the recorded v1 contract are
unchanged. The lists only define the choices: saving a room with a name that is not listed adds it; renaming an entry
renames it on its rooms in the same transaction (each room audited); an entry in use cannot be deleted; a duplicate name
is 409. Audit entity types: `room_zone`, `room_type`.

## Booking channel (added after v1)

`POST` / `PUT /api/v1/stays` accept an optional `booking_channel`: `walk_in`, `phone`, `line` or
`page_chat` (Facebook page chat; `BookingChannels`); `""` clears it, and leaving the field out keeps the stored value, so
v1 clients do not erase it. Anything else is 422 `{booking_channel: กรุณาเลือกช่องทางการจองที่ถูกต้อง}`. Stay rows
(snapshot, search, create/update responses) end with `booking_channel` (null when not recorded), after
`feedback_rating`; the contract test ignores that one key (deviation D-27). The reports page groups bookings that
start in the range by channel (count, share, guests, nights, net revenue of checked-in stays) on the client.

## Short stays (added after v1)

A booking is overnight (v1) or a short stay ("พักชั่วคราว", D-38): `stay_mode` = `overnight` (default, also when the
field is left out) or `short` (else 422 `{stay_mode: กรุณาเลือกโหมดการจองที่ถูกต้อง}`). A short stay is a few hours
on one day: `check_out_date` is ignored and stored equal to `check_in_date`; `start_time` (`HH:mm`, Bangkok time) is
required (`กรุณาระบุเวลาเข้าพัก`); `short_price` (baht) defaults to `ShortStay__PriceBaht` (200) and the stay lasts
`ShortStay__Hours` (2). Extra bed, pets and deposit are not used (stored as none). Net total = short price + extension
charges − discount. Rules: a short stay on day D clashes with an overnight stay that covers the whole day (check-in
before D, check-out after D), not with one that arrives or leaves on D; two short stays of a room clash when their times
overlap (`{start_time: ห้องนี้มีการพักชั่วคราวทับซ้อนในช่วงเวลาที่เลือก}`); nobody checks in to a room while a short-stay
guest is checked in there, and a short stay does not check in while another guest is
(`{room_id: ห้องนี้ยังมีผู้เข้าพักอยู่ กรุณาเช็กเอาต์ก่อน}`); the mode cannot change while checked in. Stay rows end with
`stay_mode, start_time, duration_hours, extension_hours, short_price_satang, extension_fee_satang` after
`booking_channel` (the contract test ignores them). Short stays count no nights (occupancy, guest nights) but their
revenue counts as usual. Migration `AddShortStays` (both providers) adds the columns and widens `ck_stays_dates`.

## Staff accounts (added after v1)

Passwords need at least `Auth__PasswordMinLength` characters (default 10) and no composition rules. Admins cannot
change their own role or deactivate themselves (422), and the last active admin cannot be demoted or deactivated (422
`ต้องมีผู้ดูแลระบบที่ใช้งานอยู่อย่างน้อย 1 คน`). A new password, role, email or status gets a new security stamp, so the
user's other sessions end at the next check (every `Auth__SessionCheckSeconds`, default 60); changing your own
password keeps the current session. Duplicate email: 409. Audit entity type `user` (`create`, `update`, `password`),
without hashes.

## Guest feedback (added after v1)

Guests rate their stay themselves (D-30). After check-out, staff with the `checkout` ability open the booking's link
(`GET /api/v1/stays/{id}/feedback-link`; the dashboard shows it with a QR code right after check-out and in the booking
menu) and the guest opens it on their phone without signing in. The token in `/feedback/{token}` is the booking id
sealed with ASP.NET Core Data Protection (purpose `StayBook.GuestFeedback.v1`, keys in `Storage__KeysPath`): nothing is
stored for it, it cannot be guessed or altered, and losing the key ring invalidates open links.

The page asks four ratings 1–5 (`overall_rating`, `cleanliness_rating`, `service_rating`, `facility_rating`),
an optional `would_return` (`yes`/`no`, optional since 2026-12-03; stored as null when left out), an optional `comment` (≤ 1000 characters) and an optional `nickname` (≤ 50, added 2026-12-02); errors are shown inline (422) in Thai or,
with `?culture=en`, English. One answer per booking (`feedbacks.stay_id` is unique), but guests may answer again at any
time (2026-12-03): the thank-you page links to `?again=1`, which opens the form filled with the answer, and a new post
replaces it (audited with before and after). The link has no end date; before check-out the page says so.
`Feedback__LinkDays` (3) now only sets how long after check-out a room QR code still finds the booking and how long
the staff page lists a booking as waiting for an answer. `Feedback__PublicBaseUrl` sets the address used in links (otherwise the one staff use, which only works for
guests on the resort network). Posts are limited to 20 per minute per IP. Audit: action `feedback` on `stay`, no user,
the guest's IP. The page sends `Cache-Control: no-store` and `X-Robots-Tag: noindex`, and names only the room and dates.

Room QR codes (2026-12-02): `/feedback-qr` prints one code per room to leave in the rooms. Each carries the room id sealed
under its own purpose (`StayBook.RoomFeedback.v1`, so it is not a booking link and never expires). Scanning it opens the
form for the booking currently in that room; guests can answer during their stay. The answer is stored like a link
answer (one per booking, `feedbacks`), so it appears on the feedback page and in the reports at once.

The guest page is always light (white and blue, `ViewData["ForceLight"]`), rates with stars, and after an answer
offers the resort's Facebook and TikTok (`Feedback__FacebookUrl`, `Feedback__TikTokUrl`; hidden when empty).
`GET /api/v1/feedback` items end with `nickname`; `would_return_count` counts "yes" among `would_return_answers`
(answers that include that optional question, added 2026-12-03). The follow buttons show the real Facebook and TikTok
marks (Simple Icons, CC0): Facebook in the app's blue, TikTok black in the app's navy ink.

## Emoji (2026-12-02)

The app does not accept emoji: every trimmed text input (`Coerce.TrimStr`) and the guest comment and nickname drop
emoji, flags, skin tones and joiners (`Coerce.StripEmoji`); the browser removes them from text fields as they are typed
(`Scripts/core/no-emoji.js`). Thai, Latin, digits and ฿ are kept.
