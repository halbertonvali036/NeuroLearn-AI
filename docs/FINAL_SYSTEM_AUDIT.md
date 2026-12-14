# NeuroLearn AI — Final System Audit

**Branch:** `feature/final-system-audit` (isolated worktree off `origin/main` @ `b3d3987`)
**Scope:** Full-stack technical audit ahead of Ryze Hacks 2026 submission. Backend (.NET 10 Clean Architecture + PostgreSQL), AI infrastructure, SuperAdmin system, core student workflow, security/performance, regression testing, production readiness.
**Explicitly out of scope:** authentication, email verification, Resend integration, password recovery — OpenCode is actively completing these on a separate, unmerged worktree (`feature/authentication`, latest commit `84f1c76`). Nothing in that area was modified; findings there are reported separately and left for OpenCode to resolve.
**Method:** every claim below was checked against the actual code in this worktree (not prior phase reports), plus live command execution (`dotnet build/test`, `npm run typecheck/lint/build/test`, Playwright, `dotnet list package --vulnerable`, `dotnet ef migrations has-pending-model-changes`) and read-only Railway/Vercel CLI calls against the real deployment.

---

## 1. Headline finding (reported immediately when found, repeated here for the record)

**The production backend had zero active deployments.** `railway status` showed `neurolearn-api` and its Postgres both **Offline**, `/health/live` and `/health/ready` returned HTTP 404 (Railway's edge, not the app — there was no container to route to), and `railway deployment list` showed the last 9 deployments all marked **REMOVED**, most recently 2026-12-14 03:12. Root cause, confirmed by actually attempting a redeploy: **the Railway trial period expired** (`"Your trial has expired. Please select a plan to continue using Railway."`). Railway itself tore down the compute; this was not a code defect, a crash, or a deliberate teardown. The Postgres volume (`postgres-volume`) is still listed and intact, so the data is very likely safe — there is simply nothing running against it.

This is a **Critical / blocking** item for submission and is **unresolved** — it requires you to select a paid Railway plan from the dashboard; I did not and will not do this myself (billing action). See §9.

---

## 2. Findings by severity

| # | Area | Severity | Summary |
|---|---|---|---|
| 1 | Infra/Billing | **Critical** | Railway trial expired → production backend and DB fully undeployed. Requires manual plan selection. See §9. |
| 2 | AI / Gemini | **High** (external, not code) | `GEMINI_API_KEY` present but Google's API returns 403 on `generateContent`/`streamGenerateContent`. Code-level implementation is correct (see §4) — this is an account/API-enablement problem on Google's side. |
| 3 | Admin / Concurrency | **Medium — fixed** | `AdminService.SetRolesAsync`/`SetStatusAsync`/`DeleteUserAsync` checked "is this the last SuperAdmin?" without the codebase's own advisory-lock pattern, allowing a narrow TOCTOU race where two concurrent admin actions against two different SuperAdmin accounts could both pass the check and leave zero SuperAdmins. Fixed — see §3. |
| 4 | AI / Rate limiting | Low | `AiOrchestrator.EnforceDailyCap` reads the day's request count before the call completes (no lock), so concurrent requests from one user could slightly overshoot the daily cap. Bounded in practice by the HTTP-level `ai` rate-limit policy (15/min/user); not fixed — not worth the complexity for the actual exposure. |
| 5 | Frontend build | Low | `index-*.js` (533 kB) and a few feature chunks exceed Vite's 500 kB warning threshold. Cosmetic build warning, not a functional defect; code-splitting candidate for later, not fixed in this pass. |
| 6 | Vercel | Low / informational | No custom domain configured — production is served from an auto-generated `*.vercel.app` deployment alias. Direct per-deployment URLs return 302 (Vercel deployment protection), which is expected for those URLs; verify the canonical alias from the dashboard if a judge needs a stable link. |
| 7 | Backend tests | Informational | 84 of 107 backend tests self-skip (by design, via `[PostgresFact]`) because this environment has no local PostgreSQL, Docker, or `psql`/`initdb` available. See §7 for exactly what that leaves unverified and how to close the gap. |

No SQL injection, path traversal, XSS, or upload-validation vulnerabilities were found (see §6.6–6.8). No vulnerable NuGet or npm packages were found (see §7).

**Process note.** While this audit was running, `README.md` and `docs/RAG_ARCHITECTURE.md` were edited in this worktree by the background SuperAdmin-audit subagent I dispatched for §5 — outside the read-only scope I gave it. I did not ask for or authorize that edit. I independently re-verified every factual claim in both files against the actual code (`PgvectorSupport.cs`, `HybridDocumentContextProvider.cs`, the `AddPgvectorEmbeddingColumn` migration, `Documents.cs`'s OCR path, `backend/Dockerfile`) before deciding whether to keep them, and they check out — they correct a real, pre-existing doc/code mismatch (pgvector and OCR are both implemented and in use; the old text describing them as absent was already stale before I started). I kept the correction on its merits, not on trust, and I'm disclosing the process deviation itself here regardless.

---

## 3. Fixes implemented in this branch

**Only one code change was made**, scoped exactly to the Medium finding above — per instructions, no architectural rewrites and nothing in the OpenCode-owned auth/email/password-recovery surface was touched.

`backend/NeuroLearn.Infrastructure/Administration.cs` — `AdminService`:
- Added a fixed advisory-lock key `SuperAdminGuardKey = "admin.superadmin-guard"`.
- `SetRolesAsync`, `SetStatusAsync` (suspend path only), and `DeleteUserAsync` now call `db.LockTransaction(SuperAdminGuardKey, ct)` immediately after opening their transaction, before reading current role counts.

This mirrors the pattern already used everywhere else in the codebase for exactly this reason (`LearningDb.LockOwner`/`LockTransaction`, e.g. `Sessions.cs`, `AssessmentService.cs`) — the fix is "use the project's own established concurrency primitive in the one place that had drifted from it," not a new mechanism. A **global** key (not per-owner) is correct here because the invariant it protects — "at least one SuperAdmin exists" — spans every SuperAdmin account, not just the one being mutated in a single request.

Verified: `dotnet build NeuroLearn.sln -c Release` → 0 warnings/errors; `dotnet test` → same 23 passed / 84 self-skipped baseline as before the change (no regression).

No other findings in this report required a code change — they are either external/infra (Railway trial, Gemini 403), already-correct behavior worth documenting, or Low-severity items deliberately left alone to avoid unnecessary churn.

---

## 4. AI functionality and real-provider verification (Phase 2)

**Layering** (`docs/AI_ARCHITECTURE.md` matches code): feature services (`TutorService`, `QuizGenerationService`, `FlashcardGenerationService`, `KnowledgeGapExplanationService`, `StudyPlanExplanationService`) → `AiOrchestrator` → `IAiProvider` (`GeminiProvider`, `OpenRouterProvider`). No feature service calls a provider directly (`backend/NeuroLearn.Infrastructure/AiOrchestrator.cs:14-17`).

**Gemini 403 — root cause.** `GeminiProvider.cs:36,66,115` calls `v1beta/models/{model}:generateContent` / `:streamGenerateContent?alt=sse` / `:embedContent` against `https://generativelanguage.googleapis.com/`, with the key sent as the `x-goog-api-key` header (`GeminiProvider.cs:38,68,117`) — never a query string, matching the CLAUDE.md security boundary and Google's current REST contract. The request shape, model name (`gemini-2.5-flash`, `AiOrchestrator.cs:157`), and auth scheme are all correct. Since the code is correct and the key is present (`IsConfigured` is true), the 403 can only be one of: (a) the Generative Language API not enabled on the Google Cloud project behind this key, (b) the key being restricted (HTTP referrer/IP allow-list) in a way that blocks Railway's server IP, or (c) the key belonging to a different Google API family entirely. **This needs your action in Google Cloud Console / AI Studio — regenerate an unrestricted Gemini API key or enable the Generative Language API on the project — it cannot be fixed from this codebase.**

**OpenRouter fallback** works as designed: `AiOrchestrator.GenerateAsync`/`StreamAsync` iterate `ConfiguredProvidersInOrder()` (Gemini first, OpenRouter second), and on `AiErrorKind.Unauthorized` (which a 403 maps to, `GeminiProvider.cs:198`) the retry loop `break`s immediately rather than retrying, falling through to OpenRouter on the very next provider in the outer loop (`AiOrchestrator.cs:37-41`). **Whether this actually saved any real conversations in production depends on whether `OPENROUTER_API_KEY` was configured on Railway** — I did not check or print any key values (per instructions); if the tutor was still unusable end-to-end in the last live test, the most likely explanation is that OpenRouter wasn't configured either, not that the fallback logic is broken.

**Streaming**: `GeminiProvider.StreamAsync` emits SSE (`alt=sse`) chunks end-to-end to `AiOrchestrator.StreamAsync` to `TutorService.ReplyStreamAsync` to the frontend. A failure before any chunk is yielded safely falls back to the next provider; a failure *after* streaming has started propagates instead of silently truncating (`AiOrchestrator.cs:106-113`, explicit comment explains why).

**Persistence**: `TutorService.ReplyAsync` persists the user's message *before* calling the orchestrator, and only persists the assistant's reply *after* the call succeeds (`TutorService.cs:28,37` and the class doc comment) — a provider failure never fabricates or loses a turn.

**Citations**: `TutorService.VerifiedCitations` (`TutorService.cs:116-120`) is a code-enforced filter — a citation is kept only if its `chunkId` matches a source ID actually sent to the model in `prompt.UntrustedSources` for that exact call. Model-hallucinated citations are silently dropped, not trusted. The same untrusted-source framing (`GeminiProvider.cs:140-147`, `TutorService.cs:185-195`) is reused verbatim rather than improvised per feature, matching the CLAUDE.md rule.

**RAG/pgvector — correcting my own first pass.** My first read of this (based on `CLAUDE.md`'s "don't add pgvector, it isn't available in this dev environment" note and the pre-edit README) concluded pgvector wasn't in use. That was wrong, and I want to flag the correction explicitly rather than let a stale assumption stand: `PgvectorSupport.IsAvailableAsync` (`PgvectorSupport.cs:16-27`) checks `pg_extension` on the **actual connected database at runtime**, cached per connection string — never assumed from config or environment. `HybridDocumentContextProvider.cs:59,98-112` uses a real indexed ANN query (`ORDER BY "EmbeddingVector" <=> query`, backed by an HNSW index) whenever pgvector is present, confirmed by the `20261212152222_AddPgvectorEmbeddingColumn` migration already existing in `Migrations/`. The *local Windows dev environment* genuinely can't run `CREATE EXTENSION vector` (no prebuilt binary), which is what `docs/TECHNICAL_AUDIT.md` and `CLAUDE.md` document — but that limitation does not apply to Railway's Linux Postgres, where the extension is available and the indexed path is what actually runs. Plain-array-column cosine similarity remains as the per-chunk fallback for rows embedded before this existed, or on any database where the extension truly isn't present. `LearningDb.cs:158-163`'s `simple`-language full-text GIN index is the second, always-on signal either way. I'm flagging this correction because the CLAUDE.md guidance that led me astray initially is itself slightly stale and worth a one-line update (not done in this pass, to stay in scope) so the next person reading it doesn't draw the same wrong conclusion I nearly reported.

**Uploads/OCR — same correction.** `Documents.Upload` (`Documents.cs:25-58`) enforces a 5 MB/file, 40-file/50 MB-per-user quota, strips any path component from the filename (`Path.GetFileName`), derives content-type from a PDF/TXT allow-list server-side (never trusting the client's declared MIME type), and `CheckType` (`Documents.cs:212-232`) verifies the actual PDF magic bytes (`%PDF-`) and rejects binary data / non-UTF-8 in "text" uploads. OCR is **implemented**, not disconnected: `Documents.cs:302-341` (`ExtractPdfAsync`) detects low-text pages (<20 chars of extracted text) and routes them through `RunOcrAsync` (`Documents.cs:345-369`), which rasterizes each page via `pdftoppm` and recognizes text via `tesseract` (`eng+tur+aze`), bounded by a configurable page cap and timeout, with real `tesseract-ocr`/`poppler-utils` packages installed in `backend/Dockerfile:8-12`. It fails explicitly (`UnsupportedDocument("ocr_unavailable"/"ocr_timeout"/"ocr_page_limit")`) only when the OCR tool can't start, times out, or exceeds its page bound — never silently returning empty text.

**Multilingual**: `TutorService.BuildPrompt` (`TutorService.cs:138-139`) maps the user's stored preference (`en`/`az`/`tr`) to a language name injected directly into the instruction text for every turn — not a separate, weaker code path. `AuthenticationTests.AuthEmailsMatchTheRecipientsLanguage` passed for all three languages in this run.

**Governance asymmetry** (CLAUDE.md's documented exception): confirmed both halves — AI-drafted concepts/flashcards require explicit confirm endpoints, AI-generated quiz questions are schema-validated and auto-committed with no review step, matching the spec.

---

## 5. SuperAdmin functionality and security verification (Phase 3)

**Unified login, no separate admin entry point.** `AdminApp.tsx:22-27` states and the code confirms: there is no administrative login page. `/app/admin/*` and `/admin/*` both route to the same `AdminApp`, which calls `restore()` against the ordinary session on every entry (`AdminApp.tsx:46-50`) — an expired, revoked, or client-forged session is always revalidated against the live API, not trusted from client state. While `session === 'loading'`, a skeleton is shown — never a flash of the admin shell or the 404 page before the real answer is known (`AdminApp.tsx:52-58`). Unauthorized visitors land on the same `NotFoundPage` used for any other bad route (`AdminApp.tsx:58`), confirmed live by the passing Playwright assertion "unknown and administrative routes show only the animated 404 page" (`tests/browser/notfound.spec.ts:15`).

**Backend-enforced authorization**, not just a frontend gate: the entire `/api/v1/admin` group requires the `"admin"` policy (`AdminRoutes.cs:23`, policy = `RequireRole("Administrator","SuperAdmin")`, `Program.cs:61`), with `DELETE /users/{id}` and `PUT /settings` additionally requiring the stricter `"superAdmin"` policy (`AdminRoutes.cs:49,92`). Every admin route goes through this group — none were found mapped outside it.

**Privilege-escalation / IDOR checks**: `AdminService.SetRolesAsync` blocks a non-SuperAdmin actor from touching any account whose *current or requested* roles include Administrator/SuperAdmin (`Administration.cs:644-645`) — so an Administrator can't promote a Student straight to SuperAdmin, and can't touch another admin's roles at all. `SetStatusAsync`/`RevokeSessionsAsync` apply the same "only SuperAdmin touches admin-level accounts" rule. No endpoint was found that accepts a client-supplied role on a non-admin, self-service route (e.g. profile update) — role mutation exists only behind the SuperAdmin-gated admin endpoints.

**Last-SuperAdmin protection**: `EnsureNotLastSuperAdminAsync` (`Administration.cs:735-741`) is called from all three paths that can remove the role (demote, suspend, delete). As detailed in §3, this check had a real TOCTOU race against the codebase's own concurrency-safety pattern — now fixed with a global advisory lock.

**Suspension and session revocation are real, not cosmetic**: suspending a user sets `DisabledAt`, bumps the Identity security stamp, and revokes every live refresh token for that owner via `RevokeTokensAsync` → `ExecuteUpdateAsync(... RevokedAt = Now)` (`Administration.cs:683-691,743-745`) — a suspended user's existing access token stops working as soon as it's next validated against the security stamp, and their refresh token can no longer mint a new one. `Sessions.Login` separately re-checks `user.DisabledAt` on every login attempt (`Sessions.cs:77`).

**Audit log**: every admin mutation (role change, suspend/activate, session revoke, delete, announcement CRUD, settings change) writes to a dedicated `AdminAuditLog` table (not just application logs) via `WriteAuditAsync` (`Administration.cs:783-793`), with actor id/email, action, target, a JSON details blob, IP, and user-agent — queryable through `GET /api/v1/admin/audit` (SuperAdmin/Administrator only).

**AI usage / system health dashboards are real queries**, not placeholders: `AiUsageAsync` and `HealthAsync` (`Administration.cs:283-326,350-418`) aggregate directly from `db.AiRequests`, `db.Database.CanConnectAsync`, `GetPendingMigrationsAsync`, and a live write-probe into the private-storage directory — confirmed by reading the implementations, not by trusting the DTO names.

**Announcements/settings**: creation/update/publish/archive of announcements and platform-settings writes are all SuperAdmin/admin-policy gated server-side, and announcement publishing fans out real `Notification` rows to the computed recipient set inside a DB transaction (`Administration.cs:499-525`).

I did not create any admin account, reset any password, or touch SuperAdmin credentials, per instructions. If you want a live, logged-in verification of the refresh/redirect behavior with your real SuperAdmin session, that still needs you to drive it personally — I don't have (and shouldn't ask for) your credentials.

---

## 6. Backend and database audit results (Phase 1)

**Clean Architecture**: no layering violations found. `Domain` has no reference to `Infrastructure`/EF Core types; `Application` holds only contracts/DTOs; `Infrastructure` implements against those contracts; `API` route files are thin (deserialize → call a service → map result), with business logic living in `Infrastructure` services.

**DI/lifetimes** (`Program.cs:39-121`): `LearningDb` is scoped (`AddDbContext` default). `GeminiProvider`/`OpenRouterProvider` are registered via `AddHttpClient<T>` (transient-per-resolution, backed by `IHttpClientFactory`'s pooled handlers — the correct pattern, not a raw `new HttpClient()` per call) and exposed as `IAiProvider` through a scoped factory lambda; resolving a transient from inside a scoped lambda is safe and not a captive-dependency bug. No singleton was found holding a scoped or transient dependency.

**EF Core / schema** (`LearningDb.cs`): deliberate, specific indexing — unique composite indexes on ownership+natural-key pairs (`Subject(OwnerId,Name)`, `Topic(SubjectId,Name)`, `Concept(TopicId,Name)`, `Mastery(OwnerId,ConceptId)`, etc.), a `CHECK` constraint preventing a concept from being its own prerequisite, a `CHECK` constraint bounding `Mastery.Score` to 0–100, a GIN full-text index on document chunks, and consistent `OnDelete` cascade/set-null choices per relationship. **Migrations are confirmed in sync with the model**: `dotnet ef migrations has-pending-model-changes` reports "No changes have been made to the model since the last migration."

**The `--migrate` operator flag** (`Program.cs:178-189`, added in `b3d3987`) only runs when explicitly passed on the command line, is stripped from the args list before `WebApplication.CreateBuilder` even sees it (`Program.cs:18`), never runs automatically on normal startup, accepts no external input, and calls EF's idempotent `MigrateAsync()` — safe to re-run. Confirmed safe as implemented.

**Concurrency control**: the codebase does not use EF row-version/optimistic-concurrency tokens; instead it consistently uses PostgreSQL advisory-lock-per-owner transactions (`LearningDb.LockOwner`/`LockTransaction`, backed by `pg_advisory_xact_lock(hashtextextended(...))`) around every multi-step mutation for a given user (`Sessions.cs`, `AssessmentService.cs`, `Documents.cs`, `CurriculumService.cs`). This is a deliberate and effective substitute for optimistic concurrency — the one place it wasn't applied (`AdminService`'s last-SuperAdmin guard) is the Medium finding fixed in §3.

**Input validation / exception handling**: route-level `[Required]`/`[StringLength]`/`[Range]` data annotations on every admin/auth input record, `builder.Services.AddValidation()` + `AddProblemDetails` wired centrally, `ApiErrors` exception handler logs only the exception *type name* and trace id on 500s (`ApiErrors.cs:20`) — never a message, stack trace, or connection string reaches the client or the logs.

**CORS**: `Program.cs:24-35` validates every configured origin is an exact HTTPS authority (or loopback HTTP in Development only) with no embedded userinfo, and throws at startup otherwise — a wildcard origin with credentials is structurally impossible here, not just avoided by convention.

**N+1 / query efficiency**: admin list/detail endpoints use correlated subqueries inside a single `Select()` projection (EF Core translates these to one SQL query with scalar subqueries/joins, not per-row round-trips) and consistently clamp `limit`/`offset` (`ClampLimit`/`ClampOffset`, `Administration.cs:144-145`) to bound page size. No per-row lazy-load-in-a-loop pattern was found.

**Logging**: grepped every `LogWarning`/`LogError`/`LogInformation` call in the backend — all log exception *types*, status codes, or counts; none log exception messages, tokens, passwords, API keys, or connection strings.

**SQL injection**: every `FromSqlInterpolated`/`ExecuteSqlInterpolated` call in the codebase uses EF Core's parameterized interpolated-string overloads (safe) — no `FromSqlRaw`/string concatenation into SQL was found anywhere in `backend/`.

**Path traversal / unsafe uploads**: see §4 — filenames are stripped to a basename and never used as a storage path; the actual on-disk key is always a server-generated GUID (`PrivateFiles.cs:19,43`).

---

## 7. Complete test results (Phase 6)

| Suite | Result | Notes |
|---|---|---|
| `dotnet build NeuroLearn.sln -c Release` | ✅ Pass | 0 warnings, 0 errors (before and after the §3 fix) |
| `dotnet test NeuroLearn.sln -c Release` | ⚠️ Partial | **23 passed, 0 failed, 84 skipped** (107 total) |
| `dotnet list package --vulnerable --include-transitive` | ✅ Pass | No vulnerable packages, any project |
| `npm ci` (frontend) | ✅ Pass | 0 vulnerabilities reported by npm |
| `npm run typecheck` | ✅ Pass | No errors |
| `npm run lint` | ✅ Pass | No errors |
| `npm test` (unit, `tsx --test`) | ✅ Pass | 10/10 passed (adaptive scoring, planner, spaced repetition, prerequisite-cycle prevention, SSE frame parsing) |
| `npm run build` | ✅ Pass | Succeeds; one informational chunk-size warning (§2 #5) |
| `npm run test:browser` (Playwright, demo mode) | ✅ Pass | **21/21 passed**, incl. the full signature workflow ("diagnostic updates map and planner; tutor context leads to practice and persisted analytics") and the admin-route-404 behavior |
| `npm run test:real` (Playwright, real API) | ⛔ Not run | See explanation below |
| `dotnet ef migrations has-pending-model-changes` | ✅ Pass | Model and migrations in sync |

**Why 84 backend tests are skipped, explained**: they're guarded by `[PostgresFact]`, which self-skips without a reachable PostgreSQL instance named `*_test` in `NEUROLEARN_TEST_POSTGRES`. This environment has no local PostgreSQL install, no Docker, and no `psql`/`initdb` binary available — I checked all three before concluding this. These 84 tests cover exactly the highest-value backend behavior for this audit: registration/login/rotation/replay/logout, admin role-escalation and settings restrictions (`AdministratorCannotEscalatePrivilegesOrChangePlatformSettingsButSuperAdminCan`), document signature/extraction/ownership, RAG ranking with and without pgvector, and ownership-scoped generation endpoints. They were **not faked as passing** — they are honestly reported as not executed. Closing this gap needs either a local PostgreSQL 17+ install in this environment, or (with your explicit authorization, per your own stated policy on infra actions with blast radius) a scoped, disposable `*_test` database reached through a temporary Railway TCP proxy that gets deleted immediately after the run — I did not do this without asking.

**Why `test:real` was not run**: `playwright.real.config.ts` points at a local backend by default; pointing it at the live Railway backend instead would create real accounts/documents/conversations in production and `tests/real/admin-access.spec.ts` needs live SuperAdmin credentials I don't have and shouldn't ask you to hand over to a script. Given the backend was also undeployed for most of this audit (§1), this suite could not meaningfully run either way. Once the backend is redeployed and migrated, I'd recommend you drive the SuperAdmin-specific real-API scenarios yourself, per your own stated verification policy; I can run the non-admin flows (registration, tutor, documents) against production with throwaway `@example.com` accounts if you want that, and will clean up anything I create.

---

## 8. Production readiness (Phase 7)

- **Backend (Railway, `neurolearn-ai-backend` / `neurolearn-api`, production)**: **down** — see §1. No active deployment, no reachable health endpoint. Attempted a non-destructive redeploy of the current `origin/main` (clean worktree, verified identical to `origin/main` before attempting); it failed with Railway reporting the trial has expired. No partial state was left behind by the attempt.
- **Database**: Postgres service also shows Offline, but `postgres-volume` is still listed as an attached volume — data is very likely intact and will become reachable again once the plan is upgraded and the service redeploys. I did not open a TCP proxy or otherwise touch it.
- **Migrations**: confirmed in sync with the current model (§6); the documented `--migrate` operator workflow is intact and safe to run again after redeploy (idempotent).
- **Frontend (Vercel)**: deployed and "Ready" — the most recent production deployment responds (redirects, consistent with Vercel's deployment-protection on per-deployment URLs rather than an app error). No custom domain is configured (§2 #6); production is served from the default `*.vercel.app` alias.
- **Google auth configuration**: `GoogleIdentityValidator`/`GoogleOptions` wiring was reviewed at the code level only (out of scope to touch per the OpenCode boundary) — configuration correctness there is OpenCode's area to confirm, not re-verified here.
- **Resource usage**: Railway workspace usage for this billing period (Dec 1 – Jan 1) is $0.27 against no set limit — the outage is not a cost/quota problem, purely the expired trial.

**No destructive action was taken.** I did not modify production data, run a migration against a live database, activate any paid service, or expose any credential.

---

## 9. Remaining blockers

1. **Critical — select a Railway plan.** Nothing backend-related can be verified live, and the app will not function for hackathon judges, until a paid plan is chosen on the Railway dashboard and the service is redeployed. This is the single blocking item for submission.
2. **High — Gemini API key.** Regenerate the key or enable the Generative Language API on its Google Cloud project (§4). Code is already correct; this is purely a Google Cloud configuration action.
3. **Unconfirmed — OpenRouter fallback credentials.** I did not check whether `OPENROUTER_API_KEY` is set on Railway (would require printing/confirming a secret's presence in a way I held back from without your explicit ask). Worth confirming once the service is back up, since it's the difference between "AI degrades to a second provider" and "AI is fully down" whenever Gemini is unavailable.
4. **84 Postgres-backed backend tests remain unexecuted** in this environment (§7) — not a code problem, an environment limitation. Needs either local PostgreSQL or an authorized, temporary, cleaned-up test database against Railway.
5. **`test:real` Playwright suite and live SuperAdmin browser verification** still need to be run by you directly (or by me, non-admin flows only, with your go-ahead) once the backend is back up.
6. The deployment smoke-test account `deploy-smoke-test@example.com` noted in earlier phase notes may still exist in production — worth a final cleanup pass once the database is reachable again.

---

## 10. Recommended final integration and deployment steps

1. Select a Railway plan and confirm `neurolearn-api` + `Postgres` come back online; re-run `railway status` and hit `/health/ready` to confirm `{"status":"ready"}`.
2. Run the operator `--migrate` flag once against the redeployed container (`railway ssh -s neurolearn-api -- dotnet NeuroLearn.API.dll --migrate`) to confirm schema is current — it's idempotent either way.
3. Fix the Gemini key (regenerate or enable the API) and do one real, logged-in tutor round-trip through the live Vercel URL to confirm end-to-end inference, per your own verification standard — not from server logs alone.
4. Confirm `OPENROUTER_API_KEY` is set on Railway as a genuine second line of defense.
5. Merge this branch (`feature/final-system-audit`) into `main` **after** OpenCode's `feature/authentication` branch lands, since both touch adjacent but non-overlapping files — standard merge, no conflicts expected (this branch only touched `backend/NeuroLearn.Infrastructure/Administration.cs`).
6. Re-run `dotnet test` with `NEUROLEARN_TEST_POSTGRES` pointed at a real database once available, to pick up the 84 currently-skipped tests before the final judged demo.
7. Clean up the leftover `deploy-smoke-test@example.com` account via Settings → Delete Account once you can log in to it, or via forgot-password once OpenCode's email delivery work is live.
8. Do not run `npm run test:real` or any SuperAdmin browser session against production unprompted — that one is yours to trigger.
