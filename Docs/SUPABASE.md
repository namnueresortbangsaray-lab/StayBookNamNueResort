# Running Stay Book on Supabase (PostgreSQL)

Stay Book runs on SQLite or PostgreSQL (`Database__Provider`, D-31). Supabase is used only as a PostgreSQL server: no
Supabase Auth, Storage, anon/publishable key or service-role key is involved, and the browser never talks to Supabase.
Uploads, ID card photos, logs and the Data Protection keys stay on the app's own storage (`/app/storage`).

## 1. Get the connection details

Supabase dashboard → the project → **Connect** (top bar) → **Session pooler**. It shows a URI like

```
postgresql://postgres.<project-ref>:[YOUR-PASSWORD]@aws-1-ap-southeast-1.pooler.supabase.com:5432/postgres
```

| Connection | Host / port | Use |
|---|---|---|
| Direct | `db.<ref>.supabase.co:5432` | IPv6 only (unless the IPv4 add-on is bought); Docker Desktop cannot reach it |
| **Session pooler** | `aws-…pooler.supabase.com:5432`, user `postgres.<ref>` | IPv4, behaves like a direct connection. **Use this** |
| Transaction pooler | same host, port `6543` | Works (the app turns prepared statements off on port 6543), but migrations and `db:transfer` are safer on 5432 |

The database password is the one set when the project was created (Project Settings → Database → Reset database
password if it is lost). SSL is always required (`Require` unless the URI says otherwise).

## 2. Put it in `.env` (never commit `.env`)

Either the parts (no escaping needed, whatever the password contains):

```dotenv
Database__Provider=Postgres
SUPABASE_DB_HOST=aws-1-ap-southeast-1.pooler.supabase.com
SUPABASE_DB_PORT=5432
SUPABASE_DB_NAME=postgres
SUPABASE_DB_USER=postgres.<project-ref>
SUPABASE_DB_PASSWORD=<database password>
```

or the whole URI (`ConnectionStrings__Postgres=postgresql://…`; characters such as `@ : / ? # %` in the password must
then be percent-encoded, e.g. `@` → `%40`). `ConnectionStrings__Postgres` wins when both are set; a keyword string
(`Host=…;Username=…;Password=…`) works there too.

Keep `ConnectionStrings__Sqlite` (compose sets it): `db:transfer` reads the SQLite file from there.

## 3. Create the tables and move the data

Tables are created only by the EF Core migrations in `Data/Migrations/Postgres` (never by hand in the Supabase UI):
`InitialSchema` (all tables, constraints and indexes) and `EnableRowLevelSecurity`.

```bash
make backup                                     # SQLite safety copy first
docker compose build web                        # image with the PostgreSQL support
docker compose stop web backup                  # nothing changes in SQLite during the copy
MSYS_NO_PATHCONV=1 docker compose run --rm --no-deps web db:transfer --from=sqlite --to=postgres --truncate
# set Database__Provider=Postgres in .env, then
docker compose up -d                            # the app now uses Supabase
```

The image's entrypoint is already `dotnet StayBook.dll`, so `run … web` takes only the command and its options; with
`dotnet StayBook.dll` repeated, the arguments are not a CLI command and the container starts the web app instead.

`db:transfer` applies the PostgreSQL migrations, then copies every table in foreign-key order inside one transaction,
keeping ids, password hashes, timestamps and the order of bookings, and fails if a source row is missing afterwards. It
prints `table  source -> target`. Run it **before** the app first starts on Supabase: with `Database__Seed=true` the app
seeds a demo admin and five rooms into an empty database, and `--truncate` is what replaces them. Re-running is safe.

If the first start after the switch takes more than 30 seconds to reach Supabase, the app stops with a timeout and Docker
restarts it (`restart: unless-stopped`); this happened once on 2026-11-25 and the second start worked at once.

Check in Supabase: Table Editor shows `users, rooms, room_zones, room_types, guests, stays, checkout_inspections,
feedbacks, attachments, stay_id_photos, audit_logs` and `__EFMigrationsHistory`, each marked RLS enabled.

## Row level security

`EnableRowLevelSecurity` turns RLS on for every table, including `__EFMigrationsHistory`, with **no policies**. The app
connects as the tables' owner (`postgres`), which RLS does not restrict; Supabase's Data API roles (`anon`,
`authenticated`) can read and change nothing, so the project's public API key does not expose guests, bookings or
password hashes. A new table needs `ALTER TABLE … ENABLE ROW LEVEL SECURITY` in its PostgreSQL migration (a test checks
every table). Never add public policies and never put the service-role key into this app.

## Backups

`db:backup` (the compose `backup` service, daily) exports the whole PostgreSQL database into a SQLite file
`stay-book-YYYYmmdd-HHMMSS.sqlite` in the backups volume, the same format as on SQLite, keeping `BACKUP_KEEP` files. The
free Supabase plan keeps no downloadable backups, so keep this service running and copy the volume off the machine.

## Rollback

Set `Database__Provider=Sqlite` and `docker compose up -d`: the SQLite file is untouched by the transfer, but it misses
whatever was saved on Supabase since. To bring that back first:

```bash
MSYS_NO_PATHCONV=1 docker compose run --rm --no-deps web db:transfer --from=postgres --to=sqlite --truncate
```

A backup file can also be restored into Supabase: point `ConnectionStrings__Sqlite` at it and run
`db:transfer --from=sqlite --to=postgres --truncate`.

## Development

- New migrations go into both sets: `make migrations-add NAME=AddX` runs `dotnet ef migrations add` for
  `AppDbContext` (SQLite, `Data/Migrations`) and `PostgresAppDbContext` (`Data/Migrations/Postgres`). A test fails if
  either model has changes without a migration.
- `dotnet test` runs every data test on SQLite and on PostgreSQL 17 in Docker (Testcontainers); set
  `STAYBOOK_TEST_POSTGRES` to an admin connection string to use another server.
- PostgreSQL text columns use the `C` collation, so names sort and compare by code point exactly as on SQLite (a Thai
  language collation would ignore leading vowels such as โ). Bookings created in the same second keep their insertion
  order through the identity column `stays.rowid` (SQLite's implicit rowid).
