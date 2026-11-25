# Running Stay Book on Railway

Railway builds `Dockerfile` from GitHub (settings in `railway.json`: Dockerfile build, health check `/health`, restart
on failure) and runs one container. Uploads, ID card photos, logs and the Data Protection keys live on a volume mounted
at `/app/storage` (the app's default paths all live there); the database is either Supabase (section A, the resort's
live set-up) or a SQLite file on that volume (section B, a trial with sample data). Rehearsed locally on 2026-11-18
with a root-owned volume, a proxy header and a redeploy.

## A. Production: Railway + Supabase

The data stays in Supabase (D-31, [SUPABASE.md](SUPABASE.md)); Railway only runs the app and keeps its files.

1. **Service.** Sign in at railway.com with GitHub and allow the Railway app to see the repository. New Project →
   Deploy from GitHub repo → the Stay Book repository (branch `main`). The first build takes several minutes (Node,
   .NET SDK). Service → Settings → Deploy → Regions: pick **Southeast Asia (Singapore)**, the closest to the guests
   and to a Supabase project in Tokyo (`ap-northeast-1`); every query crosses that link.
2. **Volume.** Service → right click → Attach volume (or Ctrl/⌘K → "volume"), mount path **`/app/storage`**. Without
   it every deploy creates new Data Protection keys: everyone is signed out and every guest feedback link and QR code
   already handed out stops working, and uploaded files are lost.
3. **Variables.** Service → Variables → Raw editor. The owner types the password; it never goes into the repository
   or a chat:

   ```dotenv
   RAILWAY_RUN_UID=0
   PORT=8080
   App__TrustForwardedHeaders=true
   Database__Provider=Postgres
   Database__AutoMigrate=true
   Database__Seed=false
   SUPABASE_DB_HOST=aws-0-<region>.pooler.supabase.com
   SUPABASE_DB_PORT=5432
   SUPABASE_DB_NAME=postgres
   SUPABASE_DB_USER=postgres.<project-ref>
   SUPABASE_DB_PASSWORD=<typed by the owner>
   PGSQL_SSLMODE=Require
   ```

   - `RAILWAY_RUN_UID=0`: Railway volumes belong to root and the image runs as uid 1654; without it the app stops with
     `Access to the path '/app/storage/keys' is denied`.
   - `PORT=8080`: the port Kestrel listens on, so Railway's proxy sends traffic there.
   - `App__TrustForwardedHeaders=true`: Railway terminates HTTPS; the app then sees `https` and marks cookies `Secure`.
   - `Database__Seed=false`: the staff accounts and rooms already exist in Supabase; no demo admin is created.
   - Host, port and user as in the local `.env` (Supabase → Connect → Direct → Session pooler, port **5432**).
4. **Domain.** Settings → Networking → Generate Domain (target port 8080) → `https://<name>.up.railway.app` (or a
   custom domain). Then add `Feedback__PublicBaseUrl=https://<name>.up.railway.app` to the variables, so the guest
   feedback links and QR codes open from any phone, and let Railway redeploy.
5. **Check.** Deployments → the deploy turns Active once `/health` (which queries the database) answers; open the
   address, sign in with an existing staff account.

Before the address is shared, the app is on the public internet with guests' personal data:

- No account may still use the seed password `ChangeMe123!` or another weak one; change them on the ผู้ใช้งาน page.
  Sign-in failures are throttled per IP and per account, and writes are rate-limited.
- Staff use one installation only. Attachments and ID card photos are stored on the volume of the installation that
  received them, so a second installation (the local Docker stack) on the same Supabase project cannot show them.
  Files already uploaded locally are copied to the volume before switching (`/app/storage/uploads`); on 2026-11-25
  there were none.
- The keys on the volume differ from the local ones: after switching everyone signs in once more, and feedback links
  made by the local installation stop working (they pointed at the resort network address anyway).
- Backups: Supabase keeps its own daily backups (plan dependent). For an independent copy, keep the local stack's
  `backup` service running: on PostgreSQL `db:backup` exports the Supabase data into a SQLite file every day
  (`BACKUP_INTERVAL_SECONDS`, newest `BACKUP_KEEP` kept).

Pushes to `main` redeploy automatically; the database and the volume keep the data.

## B. Trial with sample data (SQLite on the volume)

Do not put real guests on a public trial (names, phones and ID card photos are personal data), and never point a trial
at the resort's Supabase project. Steps 1, 2 and 4 as above; variables:

```dotenv
RAILWAY_RUN_UID=0
PORT=8080
App__TrustForwardedHeaders=true
Database__Seed=true
DEMO_ADMIN_EMAIL=admin@staybook.local
DEMO_ADMIN_PASSWORD=<a long password, not ChangeMe123!>
```

`Database__Seed=true` creates the admin and the five sample rooms on an empty database only; it never overwrites. Sign
in with that admin, change its password, and add trial accounts (front desk / housekeeping) on the ผู้ใช้งาน page.

- One instance only: SQLite and a Railway volume do not support replicas.
- The `backup` service of `docker-compose.yml` does not run here; use Railway's volume backups or download the database
  (`/app/storage/database/staybook.db`) from time to time.
- To start the trial over: delete and re-create the volume (or the service).

Optional in both: `UPLOAD_MAX_BYTES`, `IdPhotos__RetentionDays`, `SESSION_LIFETIME` as in `.env.example`.
