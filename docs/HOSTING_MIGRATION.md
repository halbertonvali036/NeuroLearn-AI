# Hosting Migration: Railway → Render (API) + Neon (Postgres)

**Why:** Railway's trial ended and production was fully undeployed (see `docs/FINAL_SYSTEM_AUDIT.md`). Per explicit decision, we are not purchasing a Railway subscription - we're moving to a genuinely free-tier stack instead: **Vercel** (unchanged, frontend), **Render Free** (API, Docker), **Neon Free** (Postgres), **Gmail API** (unchanged, email), **Gemini + OpenRouter free tiers** (unchanged, AI). Both Render and Neon's free tiers require **no credit card** to sign up (verified against each provider's current docs as of this migration, December 2026).

This doc is split into what's already done (code changes, verified by full regression) and what needs **your** action (account creation, secrets) - per your instruction, I never create third-party accounts or enter payment details on your behalf, and secrets are never printed or committed.

---

## Session checkpoint (stopped here by explicit request - paused for the night, resume tomorrow)

**Everything below "Part A" is done, committed, and pushed to `main` (`c6fabd7` at checkpoint time).** No Render or Neon account exists yet, nothing has been deployed anywhere, and no further code changes or deployments were made after this checkpoint. The isolated worktree/branch (`integration/hosting-migration`, also pushed) can be discarded or kept - `main` already has everything from it.

**Resume here tomorrow by starting at Part B** - it's entirely manual account creation on your side (Neon, then Render), using the exact steps and env var checklist below. Nothing requires me to re-derive context: this file plus `docs/FINAL_SYSTEM_AUDIT.md` (production-outage root cause and the one backend fix from that audit) are the complete state. Local disposable test infrastructure used this session (a scratch Postgres cluster, a locally-run API instance for debugging) was stopped and left no running processes.

---

## Part A - Already done (code + branch work)

### A1. Branch integration
`main` now includes `feature/email-production` (Gmail API + Brevo email delivery, commit `0e49a2f`) and `feature/final-system-audit` (SuperAdmin concurrency fix, corrected RAG/OCR docs), merged via a fast-forward push after a clean full regression run (no conflicts - the two branches touched disjoint files).

### A2. Railway data export - skipped by your decision
Investigated whether the old Railway Postgres data could be exported for free. Doing so would have required briefly reviving the Postgres container (a mutating infra action on an expired trial, with no guarantee it would even work for free) - you chose to skip recovery and start with a fresh Neon database instead. No Railway action was taken.

### A3. Backend made Render-compatible
- **Port binding**: the Dockerfile's `ENTRYPOINT` now runs `dotnet NeuroLearn.API.dll --urls http://0.0.0.0:${PORT:-8080}` - binds to whatever `$PORT` Render injects (Render's default is `10000`), falling back to `8080` for any host that doesn't set it (Railway, local `docker run`).
- **Memory**: Workstation GC + a 300 MiB hard heap cap (`DOTNET_gcServer=0`, `DOTNET_GCHeapHardLimit=0x12C00000`) keep the app well under Render Free's 512 MB container limit, leaving headroom for Npgsql/Kestrel native buffers and the OCR child processes (Tesseract/`pdftoppm` run as separate OS processes, outside the managed heap).
- **OCR dependencies**: unchanged - `tesseract-ocr` (`eng`/`tur`/`aze`) and `poppler-utils` are still installed in the Docker image.
- **Migrations without shell access**: Render's free tier has no SSH/exec and no free one-off "Jobs" feature, unlike Railway's `railway ssh`. Added `POST /ops/migrate`, a secret-token-gated endpoint (`Operations__MigrationToken` - you set a random value, send it back in an `X-Migration-Token` header once after each deploy that needs a migration). Disabled entirely (`404`, not `401`) unless that token is configured, and `MigrateAsync()` is idempotent - calling it twice is harmless.
- **Reverse-proxy client IP**: generalized the Railway-specific `X-Real-IP` trust setting into `Auth__TrustProxyClientIpHeader`, which now also supports Render's `X-Forwarded-For` (including comma-separated hop chains).
- **render.yaml**: added at the repo root for a reproducible Blueprint deploy (optional - manual dashboard setup also works, see Part B).
- Health/readiness endpoints (`/health/live`, `/health/ready`), CORS, HTTPS/HSTS, JWT, and cookie configuration were already host-agnostic via existing config keys - no changes needed, just correct values on Render (Part C).

### A4. Persistent storage moved off disk
Render's free-tier filesystem is **ephemeral** - wiped on every restart or redeploy. Two things used to live on disk and now live in Postgres instead:
- **Uploaded documents**: `IPrivateFiles` is now backed by a new `FileBlobs` table (bytea column), bounded by the existing 5 MB/file, 50 MB/user upload quota - so this never grows unbounded. No behavior change from a user's perspective.
- **ASP.NET Data Protection keys** (used for password-reset tokens, antiforgery, etc.): now persisted via the official `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` package into a `DataProtectionKeys` table, instead of a mounted volume. This also means every instance (if you ever scale beyond one) automatically shares the same keys.

All of the above is merged, migrated (`PersistentStorage` EF migration), and verified: **full backend regression 122 passed / 4 self-skipped (OCR, by design) / 0 failed**, re-run after every change, including a live OCR round-trip against real `tesseract`/`pdftoppm` reading bytes back out of the new Postgres-backed storage. Docker itself isn't available in this environment, so the image could not be built/run locally - **this is a real verification gap you should close by doing one test deploy before trusting it fully** (Part D has the exact check).

---

## Part B - Your action: create the two accounts

### B1. Neon (Postgres) - free, no card required

1. Go to Neon's sign-up page and create an account (GitHub or email).
2. Create a new project. Pick any region close to Render's region (pick the same region in step B2 below for lowest latency - e.g. both in `us-east` / Oregon-equivalent).
3. Neon gives you a connection string immediately after project creation, shaped like:
   `postgresql://<user>:<password>@<endpoint>.neon.tech/<database>?sslmode=require`
4. **Enable pgvector** (included free on every Neon plan, but the extension must still be created once per database): open Neon's SQL editor for your new project and run:
   ```sql
   CREATE EXTENSION IF NOT EXISTS vector;
   ```
   This app already runtime-detects pgvector (`PgvectorSupport.cs`) and uses it automatically once present - no app config needed beyond this one SQL statement.
5. **Connection pooling**: Neon provides a pooled connection string variant (look for a "Pooled connection" toggle/tab next to the connection string in the dashboard - it inserts `-pooler` into the endpoint hostname). **Use the pooled connection string** for `ConnectionStrings__Main` on Render - Npgsql's own internal connection pool plus Neon's PgBouncer-based pooler together handle the serverless scale-to-zero behavior correctly (Neon's free-tier compute suspends after 5 minutes idle and resumes in a few hundred milliseconds on the next query - the pooler absorbs that transparently).
6. Note: Neon's free tier includes 1 GB storage and 100 compute-hours/month per project - comfortably enough for a hackathon demo's document uploads and usage.

**Once you have the pooled connection string, you have two options for the rest of this phase:**
- **(a)** Paste it to me (as you would've for a disposable local test DB) and I'll run the EF migrations against it directly, verify schema/index/pgvector compatibility, and confirm data integrity before you deploy - the fastest, most verified path.
- **(b)** Run the migration yourself: from `backend/`, set `ConnectionStrings__Main` to the pooled connection string and run `dotnet ef database update --project NeuroLearn.Infrastructure --startup-project NeuroLearn.API`.

Either way, nothing is written to Neon until this step - creating the project alone costs nothing and commits to nothing.

### B2. Render (API) - free, no card required

1. Go to Render's sign-up page and create an account (GitHub sign-in is easiest since it can auto-detect `render.yaml`).
2. **New → Web Service → Build and deploy from a Git repository**, connect the `NeuroLearn-AI` GitHub repo.
3. If Render detects `render.yaml` at the repo root, it offers to apply it as a Blueprint - accept it, which pre-fills most settings from Part A3's `render.yaml`. Otherwise, configure manually:
   - **Runtime**: Docker
   - **Dockerfile Path**: `backend/Dockerfile`
   - **Docker Build Context Directory**: `backend`
   - **Instance Type**: Free
   - **Health Check Path**: `/health/ready`
4. **Do not click Deploy yet** - first add the environment variables in Part C, since the very first deploy will fail its health check until migrations are applied (expected - see Part D for the exact order of operations).

---

## Part C - Render environment variable checklist

Set these in Render's dashboard under the service's **Environment** tab. Columns marked **secret** should never be pasted into chat, committed, or logged - enter them directly in Render's UI.

| Variable | Value | Secret? |
|---|---|---|
| `ConnectionStrings__Main` | Neon's **pooled** connection string from B1 | Yes |
| `Jwt__SigningKey` | A new random Base64 value, **≥32 bytes** - generate with `openssl rand -base64 48` (do **not** reuse the old Railway key) | Yes |
| `Cors__Origins__0` | `https://neurolearn-ai-nine.vercel.app` (exact, no trailing slash) | No |
| `Google__ClientId` | Your existing Google Sign-In client ID (same value as Vercel's `VITE_GOOGLE_CLIENT_ID`) | Yes (public ID, but keep consistent) |
| `Email__Provider` | `gmail` | No |
| `Email__GmailClientId` | Gmail API OAuth client ID | Yes |
| `Email__GmailClientSecret` | Gmail API OAuth client secret | Yes |
| `Email__GmailRefreshToken` | Gmail API offline refresh token | Yes |
| `Email__FromAddress` | The Gmail address the refresh token belongs to | Yes |
| `Email__FromName` | `NeuroLearn AI` | No |
| `Email__AppBaseUrl` | `https://neurolearn-ai-nine.vercel.app` | No |
| `GEMINI_API_KEY` | Your Gemini API key | Yes |
| `OPENROUTER_API_KEY` | Your OpenRouter API key - **set this one even if Gemini works**, it's the automatic fallback and was missing on Railway | Yes |
| `Operations__MigrationToken` | A new random value you generate yourself (e.g. `openssl rand -hex 32`) - this is **not** a value the app ever needs to "know" in advance; you invent it and use it in the `X-Migration-Token` header | Yes |
| `ASPNETCORE_ENVIRONMENT` | `Production` | No |
| `Auth__CrossSiteCookies` | `true` | No |
| `Hosting__TlsTerminatedAtProxy` | `true` | No |
| `Auth__TrustProxyClientIpHeader` | `X-Forwarded-For` | No |
| `Auth__RequireEmailVerification` | `true` | No |

Not needed anymore (remove if carried over from old Railway notes): `Files__Root`, `Auth__KeyRingPath` - both were disk paths, replaced by Postgres-backed storage in Part A4.

---

## Part D - Deploy order (first deploy only needs this once)

1. Create the Render service with the environment variables above (Part B2 + C), and deploy.
2. The first deploy will come up but **`/health/ready` will return 503** - expected, because Neon's schema has no migrations applied yet. Confirm the container itself started: check Render's logs for `Application started`.
3. Apply migrations once:
   ```sh
   curl -X POST https://<your-render-service>.onrender.com/ops/migrate \
     -H "X-Migration-Token: <the value you set for Operations__MigrationToken>"
   ```
   Expect `200 OK` with `{"applied": [...]}` listing the migrations it just ran.
4. Re-check `/health/ready` - it should now return `{"status":"ready"}`.
5. **Update Vercel** so the frontend points at the new backend:
   ```sh
   vercel env rm VITE_API_BASE_URL production   # remove the old Railway URL
   vercel env add VITE_API_BASE_URL production  # paste https://<your-render-service>.onrender.com
   vercel --prod                                 # redeploy frontend with the new value baked in
   ```
   (I can run these for you once you give me the Render URL - they touch Vercel, not Render/Neon secrets, so there's nothing sensitive to handle.)
6. **Cold starts**: Render Free sleeps the service after 15 minutes idle; the next request takes roughly 30-60 seconds to wake it. The frontend should show a clear "waking up the server, this can take a minute" state rather than a silent spinner or a misleading error on that first request - flagged as a small frontend follow-up, not yet implemented (see Part F).

---

## Part E - Verification plan (once Part D is complete)

Everything below needs a live deployment to check, so none of it has been run yet. In order:

1. `GET /health/live` and `/health/ready` both `200`.
2. Register a real throwaway account through the live Vercel URL - confirms DB connectivity end-to-end.
3. Restart the Render service manually (Render dashboard → Manual Deploy → "Clear build cache & deploy" or just a redeploy) and confirm the same account can still log in and its data (and any uploaded document) is still there - this is the actual proof that persistence survives a restart, which was the whole point of Part A4.
4. Google Sign-In against the live URL.
5. Password reset email delivery via Gmail API.
6. SuperAdmin login and one admin action (read-only, e.g. viewing the overview page) - **with your own SuperAdmin credentials**, per the existing policy of never provisioning or touching that account from an agent session.
7. AI Tutor: one real message, confirm a real (non-mocked) reply, confirm OpenRouter fallback behavior is at least configured (can't force a Gemini failure to prove fallback live without risking real quota, but both keys being present is the actionable fix from the prior audit).
8. Upload a PDF, confirm text extraction and (if you have a scanned PDF handy) OCR.
9. Diagnostic → Knowledge Map → Study Planner flow, confirming mastery numbers persist and match across pages.
10. Re-run the full local regression suite one more time against whatever `main` looks like after this merges, for the record.

## Part F - Known remaining gaps

- Docker image was never actually built/run in this environment (no Docker available) - the Dockerfile and Render config are correct by inspection and match Render's documented requirements, but the *first real deploy* is the actual proof.
- Frontend doesn't yet have a dedicated "the server is waking up" state for Render's cold start - worth a small follow-up if judges might hit a cold instance.
- Gemini's original 403 was never re-confirmed live (no deployment to test against for most of this work) - re-check once Render is up; `OPENROUTER_API_KEY` being set now means this is no longer a total-outage risk either way.
- Google Sign-In client ID consistency between Render (`Google__ClientId`) and Vercel (`VITE_GOOGLE_CLIENT_ID`) was never byte-for-byte diffed (would require printing a value) - worth a quick manual check.
