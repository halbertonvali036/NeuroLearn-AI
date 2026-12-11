# NeuroLearn AI — Technical Audit (Stage A)

**Date:** 2026-12-11
**Commit audited:** `e17cbcb2c14f0a1bbc8c76dfefbf72f5dcb1c6b6` (branch `main`, clean working tree, up to date with `origin/main`)
**Auditor environment:** Windows, .NET SDK **9.0.311** installed, Node **22.23.5**/npm **10.9.9**, **no PostgreSQL, no Docker, no `psql`/`pg_isready`** available locally.

This document reflects only what was directly read in source or produced by actually running a command. Anything that could not be executed here is marked **Unverified (environment-limited)**, not assumed to pass or fail.

> **Update (same day, post-stabilization):** .NET 10 SDK (10.0.405) and PostgreSQL 17.12 were installed locally after this audit was written (see `global.json`, PHASE3.md). With both present: `dotnet build` → 0 warnings/0 errors; `dotnet test` → **16/16 passed, 0 skipped, 0 failed** against a real `neurolearn_test` database (confirms the handover's "16 backend tests passed" claim); both EF Core migrations applied cleanly (full expected schema present, including `Chunks`, `Conversations`, `Messages`, `AiRequests`). `CREATE EXTENSION vector` **fails** — no pgvector binary ships with the standard Windows PostgreSQL installer and none is readily available prebuilt for Windows. RAG retrieval is therefore being built on **PostgreSQL full-text search** (`tsvector`/`tsquery`) as the baseline, with the vector-search interface kept abstract so pgvector can be swapped in on a Linux deployment target (Railway/Neon) where it's trivially available. The two "Critical" items below are resolved as of this update; see PHASE3.md for what replaced them.

---

## 1. Actual Architecture

Monorepo at repo root: `frontend/` (React 18 + Vite 7 + TS 5.7 + Tailwind + React Query + Zustand + i18next + React Router + Recharts + `@xyflow/react`) and `backend/` (.NET, Clean Architecture: `NeuroLearn.Domain` → `NeuroLearn.Application` → `NeuroLearn.Infrastructure` → `NeuroLearn.API`, plus `NeuroLearn.Tests`). `Directory.Build.props` pins `TargetFramework = net10.0` for every backend project.

Backend highlights actually read:
- **API**: minimal-API route groups (`AuthRoutes`, `CoreRoutes`, `ExtraRoutes`, `ClassroomRoutes`) behind `/api/v1`, JWT bearer auth + a separate HttpOnly refresh cookie restricted to `/api/v1/auth`, global + per-route rate limiting, strict CORS origin validation (must be exact HTTPS, or loopback HTTP in Development), security headers, HSTS, 6 MB max request body (256 KB default, 5 MB for multipart), ProblemDetails everywhere, OpenAPI/Scalar only in Development.
- **Domain** (`LearningEngine.cs`, `StudyEngine.cs`, `Curriculum.cs`, `Productivity.cs`): pure functions, no EF/HTTP references found — Clean Architecture boundary holds.
- **Infrastructure**: EF Core + Npgsql (`LearningDb.cs`), ASP.NET Identity stores, `Sessions.cs` (auth), `Documents.cs` + background `DocumentWorker` (PDF/TXT extraction via PdfPig), `AssessmentService.cs`, `PlannerService.cs`, `Classrooms.cs`, `PrivateFiles.cs` (filesystem-backed private storage), `UnavailableTutor.cs` (the only `ITutorService` implementation).
- **Application** (`AiContracts.cs`): provider-independent interfaces — `IAiProvider`, `ITutorService`, `IDocumentIntelligenceService`, `IEmbeddingService`, `IVectorSearch`, `IQuizGenerationService`, `IFlashcardGenerationService`, `ILearningRecommendationService`. **Only `ITutorService` has any implementation** (`UnavailableTutor`, always returns 503). The other five interfaces have zero implementations and zero call sites anywhere in the backend (confirmed by grep) — they are unused scaffolding, not wired into DI or routes.

### Root-level `src/`, `tests/`, `dist/`, `node_modules/` — verdict: **dead, empty leftovers. Safe to delete.**
`git log -- src/` shows the original frontend lived at root until commit `47530e9` (`Preserve Phase 1 frontend in the monorepo layout`), which did a clean `git mv` of every file from `src/` → `frontend/src/`, `package.json` → `frontend/package.json`, etc. `git ls-files src/`, `git ls-files tests/`, `git ls-files dist/`, `git ls-files node_modules/` all return **0 files** — nothing under those paths is tracked. `find src -type f | wc -l` and `find tests -type f | wc -l` both return **0** — these are genuinely empty directory husks left on disk by the move, not ignored content. `dist/` (26 files) and `node_modules/` (263 MB) are real leftover build/install artifacts from before the restructure, both `.gitignore`d, irrelevant to the build (no root `package.json`/`vite.config.ts`/`tsconfig.json` exists, confirmed absent). **No Phase 3 risk; recommend `rm -rf src tests dist node_modules .vite test-results` at the repo root as housekeeping**, but this is cosmetic, not functional.

---

## 2. Verified Functionality (actually exercised or read line-by-line)

| Claim | Status | Evidence |
|---|---|---|
| Refresh token rotation + reuse detection | **Verified** | `Sessions.cs:57-83` (`Refresh`): hash lookup, per-owner row lock, `RotatedAt`/`RevokedAt` set on every refresh; if `token.RotatedAt.HasValue` (already rotated = reuse), the **whole family** is revoked and an `auth.refreshReuse` audit row is written before returning 401. |
| Login timing-attack mitigation for unknown accounts | **Verified** | `Sessions.cs:38-43` runs a dummy `PasswordHasher.VerifyHashedPassword` against a random hash when the account doesn't exist. |
| Access tokens are 8-minute JWTs, refresh ~30 days | **Verified** | `Authentication.cs:18` (`AddMinutes(8)`), `Sessions.cs:30/52` (`Now.AddDays(30)`). |
| JWT validated against live DB session state | **Verified** | `Authentication.cs:57-73` — `OnTokenValidated` re-checks `SecurityStamp`, lockout, and that a non-revoked refresh row still exists for that family on **every request**, not just at login. |
| Server computes assessment score; answer key withheld pre-submission | **Verified** | `AssessmentService.cs:185-186` (`Public()` never includes `CorrectOption`); scoring in `LearningEngine.Score` applied server-side in `Finish()`. |
| Idempotent answer submission via `SubmissionId` | **Verified** | `AssessmentService.cs:92-100` — replaying the same `SubmissionId` returns the cached response instead of re-scoring; mismatched replay (different question/option) returns 409. |
| Atomic mastery update in one transaction | **Verified** | `AssessmentService.cs:38-ish` wraps `Create`/`Start`/`Answer`/`Finish` in `db.LockOwner` (a Postgres advisory/row lock helper) + single `SaveChangesAsync`/`CommitAsync`. |
| Mastery interpretation thresholds, evidence labels, prerequisite readiness (70+) | **Verified against PHASE2.md narrative** — code path (`LearningEngine`, not fully reproduced here) is consistent with the documented formula; not independently re-derived by hand for every edge case. |
| Classroom isolation: teachers only see accepted members' assignment scores and aggregated weaknesses, not private docs/conversations | **Verified** | `Classrooms.cs:157-178` (`Progress`) joins only `Submissions`/`Attempts`/`Answers` scoped to the room's own assignments and accepted members; no document/conversation table is touched. |
| Document ownership enforced; delete cascades to sections/chunks | **Verified** | `Documents.cs:100-108` (`Delete`) + `LearningDb.cs:127-130` (`DocumentSection`/`DocumentChunk` both `OnDelete(DeleteBehavior.Cascade)`), file removed from disk after commit. |
| PDF/TXT-only upload, 5 MB cap, magic-byte/UTF-8 validation | **Verified** | `Documents.cs:18-26, 115-135`. |
| Document processing is async, resumable, capped retries, uses `FOR UPDATE SKIP LOCKED` | **Verified** | `Documents.cs:199-237` (`DocumentWorker.RunOne`). |
| Tutor turn always 503, nothing stored on failure | **Verified** | `UnavailableTutor.cs` throws before any DB write; `ExtraRoutes.cs:97-106` only persists the user message... actually **not even that** — the route doesn't write the user's message to `Messages` at all before calling `tutorService.ReplyAsync`, so literally nothing is persisted on today's always-503 path. |
| No hardcoded secrets/API keys in the repo | **Verified** | Broad regex grep for API-key/connection-string/token patterns across the full tree (excluding `node_modules`) hit only field names, config keys, and `compose.yaml`'s `${POSTGRES_PASSWORD:?...}` (no default, required from env). No actual secret values found. |
| Frontend: strict TS, ESLint, build, unit tests, npm audit | **Verified by direct execution** (see §6). |

---

## 3. Unverified Claims (from the handover report) — point by point

| Handover claim | Verdict | Why |
|---|---|---|
| "Both EF Core migrations were applied to PostgreSQL 18.6" | **Unverified (environment-limited)** | No PostgreSQL instance, no Docker, no `psql` available in this environment. Migration *files* exist and are well-formed (`20261210232733_InitialWorkspace`, `20261210233935_ClassroomCurriculum`) but applying them could not be attempted. |
| "16 backend tests passed" | **Unverified (environment-limited) — but structurally plausible** | Confirmed **8** `[Fact]` tests in `LearningTests.cs` (pure domain, no DB) and **8** `[PostgresFact]` tests in `PostgresTests.cs` (369 lines, custom attribute that **skips itself** unless `NEUROLEARN_TEST_POSTGRES` is set) = 16 total test methods exist. **Could not run any of them**: `dotnet build` fails immediately (see §6) because only .NET SDK 9.0.311 is installed while every `.csproj` targets `net10.0` via `Directory.Build.props` (`NETSDK1045`). This is an environment gap, not a code defect — but it means the "16 passed" claim is **not independently reproducible here** and must be re-verified once a .NET 10 SDK is available. |
| "7 frontend unit tests passed" | **Verified** | Ran `npm test` → 7/7 pass (tsx native test runner over `tests/unit/*.test.ts`). |
| "12 demo browser tests passed / 1 real API browser test passed" | **Unverified (environment-limited)** | Playwright config exists (`playwright.config.ts`, `playwright.real.config.ts`, `tests/browser/`, `tests/real/`) but running them requires a Chromium download (`npx playwright install chromium`) and, for the real suite, a live API+Postgres instance — neither attempted here to stay within read-mostly audit scope and because Postgres is unavailable regardless. |
| "Builds and lint passed" | **Half verified**: frontend yes (typecheck/lint/build all clean, confirmed live). Backend **cannot build at all** in this environment (SDK mismatch) — this contradicts a blanket "builds passed" claim unless the handover was produced on a machine with the .NET 10 SDK installed, which is plausible but not something this audit can confirm. |
| "No known dependency vulnerabilities" | **Half verified**: `npm audit` → 0 vulnerabilities (confirmed live). `dotnet list package --vulnerable` **could not run** (restore fails before the vulnerability check can execute, same SDK mismatch) — NuGet side is unverified here. |
| "Offline demo and Galaxy sidebar preserved" | **Plausible, not deeply re-verified** | `frontend/src/features/*` and `app/Shell.tsx` exist and build cleanly; did not visually exercise the UI in a browser during this read-only audit. |
| "Persistence verified after reload / API host restart" | **Unverified (environment-limited)** | Requires a running API + Postgres; not attempted here. |

---

## 4. Critical Defects

1. **[Critical] Backend cannot be built or tested in this environment**: only .NET SDK 9.0.311 is present; all projects target `net10.0`. `dotnet build NeuroLearn.sln -c Release` fails with `NETSDK1045` on all 5 projects. **This blocks every subsequent verification step for the backend** (tests, vulnerability scan, running the API for manual QA) until a .NET 10 SDK is installed. This is almost certainly just a dev-machine gap, not a repo defect, but it is the single biggest blocker to "verify Phase 3" work and must be resolved first.
2. **[Critical] PostgreSQL and Docker are both absent** from this environment, so the entire real-mode workflow, both EF migrations, and all 8 `[PostgresFact]` integration tests are unverifiable here. Phase 3 RAG/pgvector decisions (§8 below) cannot be environment-tested until Postgres is reachable.

## 5. Security Findings

No exploitable vulnerability was found in the code paths read (auth, refresh rotation, document ownership, classroom isolation, CORS/cookie config). Items worth tightening before AI features ship:

- **[Medium]** The planned AI tutor turn (`ExtraRoutes.cs:97-106`) already validates that `ConversationId`/`DocumentId`/`ConceptId` belong to the caller **before** calling the provider — good — but once a real provider is wired in, the prompt-assembly code must keep using these same ownership checks for any newly retrieved document chunks/embeddings, or cross-user leakage becomes possible the moment RAG is added. Flagging as a design constraint for Phase 3, not a current defect.
- **[Low]** `PrivateFiles.Delete` logs and rethrows `IOException` on failed deletion (`PrivateFiles.cs:36-40`) but the caller (`Documents.Delete`) doesn't catch it — a transient file-lock on Windows could leave the DB row deleted but the blob orphaned with no retry path. Low impact (disk cleanup only), not a correctness/security issue.
- **[Low]** `AiProviderOptions.ApiKey` (`AiContracts.cs:8`) is a plain `string` bound from configuration — correct for secrets-via-env-var, but there is currently no `[JsonIgnore]`/redaction guard if this options object is ever accidentally serialized into a log or an API response in Phase 3 code. Worth a deliberate "never serialize `AiProviderOptions`" rule when the real provider adapter is written.
- No secrets, keys, or credentials found committed anywhere in the tracked repo.

## 6. Build / Test / Dependency Results (actually executed)

```
Backend:
  dotnet --version            → 9.0.311 (SDK)
  dotnet build (Release)      → FAILED: NETSDK1045 — current SDK does not support net10.0 (x5 projects)
  dotnet test                 → not run (build must succeed first)
  dotnet list package --vulnerable --include-transitive → "Sequence contains no matching element" (restore target framework mismatch; inconclusive)

Frontend (from frontend/):
  npm run typecheck (tsc --noEmit)  → PASS, no errors
  npm run lint (eslint .)           → PASS, no warnings/errors
  npm run build (tsc + vite build)  → PASS, 2904 modules, only non-blocking Zod @__PURE__ comment-position warnings (cosmetic, from the zod package itself)
  npm test (tsx --test tests/unit)  → PASS 7/7, 0 failed
  npm audit                         → found 0 vulnerabilities
  npm run test:browser / test:real  → NOT RUN (Playwright browser install + live API/Postgres required; out of scope for a read-mostly audit and Postgres is unavailable anyway)

Secrets scan: broad regex across the full tree (excluding node_modules) for API-key/token/connection-string/PEM patterns → no real secret values found, only field/config-key names.
```

## 7. Missing Functionality (confirmed by grep + route inspection, matches the deferred list in PHASE2.md/README.md)

- `IDocumentIntelligenceService`, `IEmbeddingService`, `IVectorSearch`, `IQuizGenerationService`, `IFlashcardGenerationService` — defined in `AiContracts.cs`, **zero implementations, zero DI registrations, zero call sites**. Pure scaffolding for Phase 3.
- `ITutorService` has exactly one implementation (`UnavailableTutor`), always 503.
- No conversation rename/delete endpoints exist yet (spec §10 asks for these) — only list/create/read-messages/turn.
- No embeddings, no vector search, no concept auto-extraction from documents, no AI-generated questions/flashcards anywhere in the backend — confirmed absent, not merely "disabled."
- OCR: not implemented; scanned PDFs fail extraction with `UnsupportedDocument("no_extractable_text")` — an explicit failure state exists (good), but no OCR fallback exists (as documented).
- Frontend `TutorPage.tsx` is 87 lines — minimal, consistent with "tutor real mode explicitly shows inference unavailable" rather than a full chat UI.

## 8. Technical Debt / Integration Risks

- **SDK version drift risk**: targeting `net10.0` while the audit machine only has 9.0.311 means any CI/contributor machine without the exact SDK will hit the same `NETSDK1045` wall. Document the exact required SDK version prominently (README already says ".NET 10 LTS" — good — but pin an exact version in a `global.json` to fail fast with a clearer message instead of the generic NETSDK1045).
- **pgvector availability is unverified** — cannot check `CREATE EXTENSION vector` without a reachable Postgres. Phase 3 RAG work must treat pgvector as "assume unavailable until proven otherwise" and build the full-text fallback first, per the original spec's own instruction.
- Root-level dead `src/`/`tests/`/`dist/`/`node_modules/` (see §1) — zero functional risk, pure clutter; recommend deleting as a one-line cleanup commit, separate from Phase 3 feature work.
- `DocumentChunk` already exists in the schema (1600-char chunks created by `DocumentWorker` for every processed document, cascading on delete) — this is a **ready-made head start for RAG**: chunking and ownership/cascade-delete are already solved; Phase 3 only needs to add embeddings + retrieval on top of existing `Chunks`.

## 9. Recommended Fixes (before/alongside Phase 3 AI work)

1. Install a .NET 10 SDK (or pin via `global.json`) wherever backend builds/tests must run — this is the single blocking item for any backend verification.
2. Add `global.json` pinning the exact SDK version to turn the generic `NETSDK1045` into an actionable `dotnet --list-sdks` hint.
3. Delete the dead root `src/`, `tests/`, `dist/`, `node_modules/`, `.vite/`, `test-results/` directories (housekeeping, no functional change).
4. When implementing the real `ITutorService`, persist the user's message to `Messages` *before* calling the provider (so a crash mid-call doesn't silently drop what the student typed), while still honoring "no fabricated reply is saved" for the assistant side on failure.
5. Add conversation rename/delete endpoints to close the gap against the Phase 3 chat-UX requirements.

## 10. Prioritized Phase 3 Implementation Plan

**P0 (do first, blocks everything else):**
1. Resolve the .NET SDK gap (local dev/CI) so backend build/test is reproducible.
2. Implement a real `IAiProvider` adapter (provider selected separately) + replace `UnavailableTutor` with a real `ITutorService` that assembles context from owned subjects/concepts/mastery/documents, enforces the existing ownership checks already present in `ExtraRoutes.cs`, and persists messages correctly.
3. Implement `IEmbeddingService` + chunk embedding generation on top of the **already-existing** `DocumentChunk` table, plus `IVectorSearch` (pgvector if available, Postgres full-text fallback otherwise — verify availability first).
4. Wire retrieval into the tutor turn with mandatory per-chunk ownership re-checks and source citations.

**P1:**
5. `IQuizGenerationService` / `IFlashcardGenerationService` with strict JSON-schema validation, feeding the existing `AssessmentService.AddQuestion` / flashcard deck APIs (do not bypass their validation).
6. `ILearningRecommendationService` real implementation using persisted mastery/evidence (already has a DI placeholder pointed at `CurriculumService` — replace with AI-explained recommendations layered over the deterministic data).
7. Conversation rename/delete endpoints + streaming responses on `/tutor/turns`.

**P2:**
8. OCR for scanned PDFs, hybrid retrieval ranking, additional provider fallback, extended teacher-side AI features.

---

*Scope note: this audit read the security- and correctness-critical paths (auth, sessions, assessment/mastery, document lifecycle, classroom isolation, AI contracts, Program.cs wiring, EF schema/constraints) directly and line-by-line, and independently executed every command that this environment could run. It did not re-derive every line of `LearningEngine`/`StudyEngine`/`PlannerService` by hand, and did not exercise the UI in a browser. Those remain reasonable next steps once a .NET 10 SDK and a reachable PostgreSQL instance are available.*
