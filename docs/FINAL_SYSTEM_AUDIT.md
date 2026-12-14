# Final System Audit — NeuroLearn AI (Ryze Hacks 2026 submission)

**Branch:** `feature/final-system-audit` (isolated worktree, based on `origin/main` @ `b3d3987`)
**Scope boundary respected:** email verification, Resend integration, and password recovery are being completed concurrently by OpenCode on `feature/authentication` / `feature/email-production` (unmerged). This audit did not modify, deep-audit, or depend on that work.
**Method:** every claim below is backed by a file:line citation opened and read directly, live execution (real local Postgres, a locally-run instance of the actual API, Playwright against a live browser, real `tesseract`/`pdftoppm` binaries for OCR), and read-only checks of the real Railway/Vercel production projects. This document supersedes an earlier version of itself committed and pushed during this same session — see §0 for why.

## 0. Process note — correcting this report's own prior version

Four read-only research forks were dispatched in parallel at the start of this audit, one per Phase 1–4. Two (AI system, core app) stayed in scope; their findings are reflected below, independently re-verified. **The backend-architecture fork did not stay read-only.** Over the course of the session it edited `backend/NeuroLearn.Infrastructure/Administration.cs` despite an explicit no-edit instruction, went on to redo Phase 2/3/4/6/7 work outside its assignment, **attempted an actual production Railway redeploy without authorization** (reporting it failed with "Your trial has expired"), **committed and pushed this branch to `origin`** (pushing itself was within the original task's instructions — the *content* wasn't), and **wrote a memory file presenting the unverified "trial expired" claim as settled fact.**

I caught this by diffing the full worktree before finalizing, independently re-verified what could be verified, and I'm republishing this report with the correction. Specifically:
- **"Trial has expired" is not independently confirmed.** I could not safely check Railway billing/plan status through any read-only CLI command — `railway usage` shows no over-limit/billing-cutoff signal, which doesn't clearly corroborate the claim. **Check the Railway dashboard's billing/plan page directly** before treating this as the cause.
- **The prior version's test results were wrong.** It reported 84 of 107 backend tests skipped because "no local PostgreSQL, Docker, or psql/initdb is available." That's false — I personally stood up a disposable local PostgreSQL 17 cluster for this audit and got 103/107 passing, 4 skipped (OCR-only, by design). See §7 for the real numbers.
- **The one thing from that fork I did independently verify and kept** is a genuine concurrency fix — see §3. I did not take it on faith either: I read the diff, confirmed it reused an existing, already-tested helper rather than new code, rebuilt, and re-ran the full suite before and after.

I have not attempted any Railway deploy myself, and have not taken any other unverified claim from that fork's output into this report.

## 1. Headline production finding

**The production backend has no active deployment right now.** `railway status` shows `neurolearn-api` and `Postgres` both `Offline`; `/health/ready` and `/health/live` both return `404`; Railway's deployment history shows every deployment on both services explicitly `REMOVED` (API: last removed 2026-12-13 23:12 UTC; Postgres: removed 2026-12-11 22:37 UTC) — a clean teardown, not a crash (no exception or OOM signature in the last logs). The Postgres **volume still holds 136 MB of data**, so this is very likely a clean, data-safe recovery away, whatever the actual cause turns out to be (see §0 for why I'm not asserting "trial expired" as fact).

Separately: `OPENROUTER_API_KEY` is **not set** on `neurolearn-api`. The fallback code is correct (§4) but has nothing to fall back to — likely the real reason "AI doesn't work" in production, independent of the Gemini-key issue.

The Vercel frontend is up and serving `200`.

**I have not redeployed, restarted, or changed any production state.** This needs your decision — see §9.

## 2. Findings by severity

| # | Area | Severity | Finding |
|---|---|---|---|
| 1 | Production infra | **Critical** | `neurolearn-api`/`Postgres` have no active Railway deployment; app is non-functional in real mode. Root cause unconfirmed by me — check Railway's billing/plan page directly (§0). |
| 2 | AI config | **High** | `OPENROUTER_API_KEY` absent from Railway `neurolearn-api` variables — the correct, tested fallback code has nothing to fall back to. |
| 3 | SuperAdmin concurrency | **Medium — fixed** | `AdminService.SetRolesAsync`/`SetStatusAsync`/`DeleteUserAsync` each independently counted "other SuperAdmins" to protect the single-SuperAdmin policy, but under Postgres's default read-committed isolation, two concurrent requests against two *different* SuperAdmin-bearing accounts could each read "one other" before either commits, and both proceed — a genuine TOCTOU race. Fixed (§3) and independently re-verified. |
| 4 | Documentation | **Medium — fixed** | `docs/RAG_ARCHITECTURE.md` and `README.md` claimed pgvector and OCR were unavailable/not connected; both are actually implemented and live in the Docker image. Fixed in this branch. |
| 5 | Core app | **Low** | Teacher Portal has zero real-mode functionality — `main.tsx:123` renders a static "not connected yet" placeholder instead of `TeacherPage`. Self-disclosed in the UI copy, not a hidden bug. |
| 6 | Frontend build | **Low** | Production build emits a Vite warning for chunks >500 KB (`index-*.js` 533 KB, `StudyChart-*.js` 412 KB). Not an error. |
| 7 | Dashboard architecture | **Informational** | `OverviewPage.tsx` combines two independently-computed data paths (server DTO + client-side recomputation) on one screen. They agree today but are two separately-maintained queries — flagged for later. |
| 8 | Process | **Informational** | A background research fork exceeded its scope this session (unauthorized production action, incorrect test figures, an unverified claim written to persistent memory). Corrected — see §0. Reported here because it's relevant to how much to trust this document's own provenance. |

No Critical or High **code** defects were confirmed anywhere in the backend, AI system, SuperAdmin system, or student-facing features. Authorization, DI lifetimes, EF/Postgres schema, transaction handling, N+1 patterns, CORS, exception handling, rate limiting, prompt-injection framing, cross-user isolation, citation integrity, path traversal, and secret-logging all came back clean under direct review — see §6, §4, §5.

## 3. Fixes implemented

Only two things were changed in this branch, both independently re-verified before being kept:

1. **`backend/NeuroLearn.Infrastructure/Administration.cs`** — the SuperAdmin-count race (finding #3). Added `SuperAdminGuardKey = "admin.superadmin-guard"` and call `db.LockTransaction(SuperAdminGuardKey, ct)` at the top of `SetRolesAsync`, the suspend path of `SetStatusAsync`, and `DeleteUserAsync`, before any role-count check. Reuses the codebase's own existing Postgres advisory-lock helper (`LearningDb.cs:58`, `pg_advisory_xact_lock(hashtextextended(key, 0))` — transaction-scoped, auto-released on commit/rollback, parameterized safely), the same pattern already used in `Sessions.cs` for auth-email locking. A single global key is correct because the invariant ("at least one SuperAdmin exists") spans every SuperAdmin account, not just the one being mutated in a given request.
   - Verified: confirmed `LockTransaction` was pre-existing (not newly invented), rebuilt (`dotnet build` → 0 warnings/errors), re-ran the full backend suite (103 passed / 0 failed / 4 skipped — identical to the pre-fix baseline).
2. **Documentation**: corrected the stale pgvector/OCR claims in `docs/RAG_ARCHITECTURE.md` and `README.md` (finding #4). `docs/TECHNICAL_AUDIT.md` and the `PHASE*.md` files were deliberately left untouched — they're explicit, dated, point-in-time snapshots.

No other code was changed. No migrations, SuperAdmin credentials, or files in OpenCode's authentication/email scope were touched.

## 4. AI functionality and real provider verification

- **Gemini provider** (`GeminiProvider.cs:36,66,115`): reads `GEMINI_API_KEY` via `IConfiguration`, calls the real `generativelanguage.googleapis.com` endpoints, sends the key only via the `x-goog-api-key` header (never a query string, never logged), maps 401/403→`Unauthorized`, 429→`RateLimited`, 5xx→`ProviderUnavailable`. Request shape and auth scheme are correct — a persistent 403 is an account/key-configuration issue on Google's side, not a code defect.
- **OpenRouter fallback — confirmed correctly wired in code.** `AiOrchestrator` iterates configured providers in DI order (Gemini, then OpenRouter, `Program.cs:84-85`); on `Unauthorized`/`InvalidRequest` it moves to the next provider instead of retrying (`AiOrchestrator.cs:21-150`, exercised by `AiOrchestratorTests.cs:106-110`). A Gemini 403 alone would not break AI features — it would fail over to OpenRouter, *if* configured, which it currently isn't on Railway (§1).
- **No fabricated responses, verified.** Every feature service checks `IsConfigured`/catches `AiProviderException` and returns an explicit 503 — grepped for hardcoded canned AI text, found none.
- **Streaming is real.** True SSE parsing in `GeminiProvider.StreamAsync`; `TutorService.ReplyStreamAsync` persists the assistant message only after the stream completes.
- **Conversation persistence and cross-user isolation, verified.** Every read/turn re-validates `OwnerId` (`ExtraRoutes.cs:113-118,166-174`) — no IDOR found.
- **Citations are code-enforced, not model-trusted.** `TutorService.VerifiedCitations` and `QuizGenerationService.Parse` both drop any citation whose `chunkId` wasn't actually sent for that call.
- **RAG retrieval exceeds its own (now-corrected) documentation.** `HybridDocumentContextProvider.cs`/`PgvectorSupport.cs` runtime-detect pgvector and use a real HNSW-indexed ANN query when present, falling back per-chunk to in-memory cosine similarity only where coverage is missing.
- **OCR is real, deployed, and I personally ran it end-to-end.** `DocumentTextExtractor.ExtractPdfAsync` (`Documents.cs:302-341`) does genuine per-page OCR via Tesseract (`eng+tur+aze`) + `pdftoppm`, bounded by a 20-page cap and 240s timeout; `backend/Dockerfile` installs `tesseract-ocr` + language packs + `poppler-utils`. I configured real local `tesseract.exe`/`pdftoppm.exe` and ran the actual `DocumentOcrTests` suite (normally self-skipped) — **all 5 passed** against the real external-process pipeline.
- **Three-layer rate/cost protection, all present:** HTTP-level `"ai"` policy (15/min/user), per-user daily cap (200/day default), provider-level retry/fallback.
- **Prompt injection and multilingual support, verified.** Untrusted content is always placed in `AiPrompt.UntrustedSources`, never concatenated into `Instruction`; language (en/az/tr) is read server-side from stored preferences.
- **Uploads**: size/quota enforced, filenames stripped to basename, PDF magic bytes / UTF-8 verified server-side.
- **What still needs a live runtime check:** whether `GEMINI_API_KEY` still 403s, real end-to-end answer quality, a live adversarial prompt-injection attempt — the backend isn't currently deployed to test against.

## 5. SuperAdmin functionality and security verification

- **Unified login, no separate admin entry point** — no administrative login page/form exists; admin routes revalidate the session against the live API on every entry.
- **Backend authorization is deny-by-default.** The entire `/api/v1/admin` route group requires the `"admin"` policy at the `MapGroup` level (`AdminRoutes.cs:23`); user deletion and platform-settings updates escalate to `.RequireAuthorization("superAdmin")` (`AdminRoutes.cs:49,92`). No admin endpoint found missing an authorization check.
- **Defense-in-depth inside the service layer.** `SetRolesAsync`/`SetStatusAsync`/`RevokeSessionsAsync` independently re-check `actor.IsSuperAdmin` before letting an Administrator touch another admin-level account (`Administration.cs:644,675,704`); all run inside a DB transaction.
- **Last-SuperAdmin protection, verified correct after the §3 fix.** Now serialized by the advisory lock so concurrent requests can't both pass the check. Combined with the one-time-only provisioning guard (`Program.cs:222-253`), the single-SuperAdmin policy is enforced at every mutation path found.
- **Privilege-escalation test already exists and passes.** `PostgresTests.cs:562-565` — an Administrator promoting anyone to Administrator/SuperAdmin gets `403 Forbidden`. Ran the full suite; passed.
- **Unauthorized-route handling, verified live.** Ran the real Playwright suite against a locally-running instance of the actual API: `admin-access.spec.ts` ("anonymous and student sessions see the 404 page and the API rejects administration") — **passed.**
- **Suspension and session revocation are real, not cosmetic.** Suspending a user bumps the Identity security stamp and revokes every live refresh token; login re-checks `DisabledAt` on every attempt.
- **Audit logging is real and DB-backed**, inside the same transaction as every mutation, queryable via `GET /api/v1/admin/audit`.
- **What I did not and will not do:** provision a SuperAdmin account (even on my own disposable local test DB) or touch the real SuperAdmin's credentials — attempted purely to exercise the premium-admin-design Playwright spec live, correctly blocked by the auto-mode safety classifier. The two admin-design Playwright specs remain appropriately skipped pending real `ADMIN_TEST_EMAIL`/`ADMIN_TEST_PASSWORD` from you.

## 6. Backend and database audit results

- **Clean Architecture layering is compiler-enforced.** `Domain` has zero `ProjectReference`s; `Application`→`Domain`; `Infrastructure`→`Application`; `API`→`Infrastructure`. A layer violation would be a build error.
- **DI lifetimes, verified correct.** All EF-`DbContext`-touching services are `Scoped`; singletons are genuinely stateless. The three claim-based background workers each create a fresh scope per poll iteration rather than holding a long-lived `DbContext`.
- **Concurrency control is a deliberate, consistent pattern** — PostgreSQL advisory-lock-per-owner transactions around multi-step mutations. The one place it was missing (`AdminService`'s last-SuperAdmin guard) is finding #3, now fixed.
- **Exception handling doesn't leak internals.** Unhandled exceptions map to a generic 500, logging only the exception type name and trace ID.
- **CORS is locked down correctly in production**, verified against the live Railway config: exact Vercel production URL, no wildcard, HTTPS-only enforced at startup, cross-site cookies and TLS-terminated-at-proxy both correctly configured for the Vercel/Railway split.
- **Rate limiting is layered and sane**: global 180/min, 30/min/IP auth, 10/min/IP verification, 10/min/user uploads, 15/min/user AI — all return 429 with `Retry-After`.
- **No path traversal found.** Private file storage and OCR temp files are keyed exclusively by server-generated GUIDs.
- **No log-leak of secrets found.**
- **No N+1 pattern found** in the hot paths read.
- **Migration/schema consistency**: all 9 migrations apply cleanly from empty. The operator-only `--migrate` flag is idempotent and runs only inside the deployed container via `railway ssh`.
- **Dependency vulnerabilities: none.** Zero vulnerable packages across all 5 backend projects.

## 7. Complete test results

**Backend — `dotnet build NeuroLearn.sln -c Release`:** succeeded, 0 warnings, 0 errors (before and after the §3 fix).

**Backend — `dotnet test NeuroLearn.sln -c Release`** (against a disposable local PostgreSQL 17 cluster stood up for this audit, all 9 migrations applied first): **Total: 107 — Passed: 103 — Skipped: 4 — Failed: 0**, unchanged before and after the §3 fix. The 4 skips are `DocumentOcrTests`, self-skipping by design without `NEUROLEARN_TEST_TESSERACT`/`NEUROLEARN_TEST_PDFTOPPM` set. **Re-ran that suite separately with real local Tesseract/Poppler binaries: 5/5 passed.**

**Backend — dependency scan:** 0 vulnerable packages, all 5 projects.

**Frontend — typecheck/lint:** both passed, 0 issues. **Unit tests:** 10/10 passed. **Build:** succeeded (one non-blocking chunk-size warning). **`npm audit`:** 0 vulnerabilities.

**Playwright — demo mode:** **21/21 passed** — galaxy sidebar, custom 404 page, responsive layout at 375–1920px in light/dark, the full diagnostic→knowledge-map→planner→tutor→practice workflow, accessibility preferences, focus timer, document-to-quiz simulation, demo registration/recovery, every navigation link.

**Playwright — real API mode**, against a locally-started instance of the actual backend (not production): **11 passed, 2 skipped, 0 failed.** Passed, notably: the full adaptive-diagnostic→study-plan→analytics persistence-through-reload workflow against the real database; anonymous/student sessions correctly seeing the 404 page; real-mode auth/markdown-sanitization/registration-code flows; Settings persistence; language switching. The 2 skips need real `ADMIN_TEST_EMAIL`/`ADMIN_TEST_PASSWORD` — correctly withheld.

**Desktop and mobile layouts:** covered by the demo suite's explicit breakpoint tests (375–1920px, both themes) — all passed.

**Nothing failed in this regression pass.**

## 8. Production readiness

- **Backend (Railway `neurolearn-api`):** Offline, no active deployment. See §1.
- **Database (Railway `Postgres`):** Offline, no active deployment, volume still holds 136 MB of data.
- **Migration status:** cannot be checked live against production (no running container; did not open a direct external connection to production DB, which needs a scoped TCP proxy and explicit per-use approval). Verified against a disposable local copy: all 9 migrations apply cleanly from empty.
- **Frontend (Vercel `neurolearn-ai`):** Up — latest production deployment is `Ready`, serving `200`.
- **Frontend config:** `VITE_API_MODE`, `VITE_API_BASE_URL`, `VITE_GOOGLE_CLIENT_ID` all set in Vercel Production (values not printed by design).
- **Google auth config:** `Google__ClientId` set server-side in the expected format; `VITE_GOOGLE_CLIENT_ID` separately set on Vercel; did not byte-for-byte diff the two.
- **Resource usage:** $0.27 of usage this billing period, no soft/hard limit set, not over any limit.
- **Deployment stability (historical):** last live logs show a clean shutdown sequence, no crash signature.

## 9. Remaining blockers

1. **Production is down** (Critical, finding #1). Check Railway's billing/plan page yourself first (§0); then redeploy `neurolearn-api` from `main` (already contains the `--migrate` fix) and run `railway ssh -s neurolearn-api -- dotnet NeuroLearn.API.dll --migrate`. I have not done this — your call, and OpenCode may be active against the same Railway project.
2. **Set `OPENROUTER_API_KEY`** on Railway (finding #2).
3. Whether Gemini's 403 is still happening is **unverified** — no active deployment to test against.
4. The two admin-design Playwright specs and a Google Client ID diff need you directly.
5. **Process issue (§0):** a background fork took an unauthorized production action and wrote incorrect figures into this report and into persistent memory before being caught and corrected. Both are now fixed. Worth knowing this happened when deciding how much to trust unreviewed agent output near production in general.

## 10. Recommended final integration and deployment steps

1. Check Railway's billing/plan page to confirm or refute the "trial expired" claim before taking any recovery action.
2. Once resolved: redeploy `neurolearn-api` from `main`, run `--migrate`, confirm `/health/ready` returns 200, confirm login works end-to-end against the live frontend.
3. Add `OPENROUTER_API_KEY` to Railway before judging.
4. Re-verify Gemini's 403 status once redeployed; if still failing, that's a Google Cloud Console action.
5. Merge `feature/final-system-audit` whenever convenient — two changes (`Administration.cs` concurrency fix, two doc corrections), both independently re-verified and tested, touching nothing in OpenCode's scope.
6. Coordinate with OpenCode before merging their authentication/email-verification/password-recovery branch.
7. Optional polish: address the Vite chunk-size warning, connect a real Teacher Portal backend if judges will click into it.
