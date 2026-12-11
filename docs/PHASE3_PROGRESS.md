# Phase 3 Progress Checkpoint

**Paused:** 2026-12-11, at the user's request, to resume later the same day (possibly from a different machine).
**Repo state at pause:** branch `main`, pre-Phase-3 baseline was `e17cbcb2c14f0a1bbc8c76dfefbf72f5dcb1c6b6`. This checkpoint is committed as **`6afe89d`** on `main` and pushed to `origin/main` (`git log -1` to confirm `git pull` landed it before resuming).

This file is the single source of truth for resuming. Read this before re-reading the original 30-section spec — it tells you exactly what's real, what's left, and in what order.

## 1. Completed and independently verified

| # | Item | Verification |
|---|---|---|
| A | Full repository audit (`docs/TECHNICAL_AUDIT.md`) | Builds/tests actually executed, not assumed |
| B | Stabilization: .NET 10 SDK installed + pinned (`backend/global.json`), local PostgreSQL 17 installed and running, dead root-level `src/`/`tests/`/`dist/`/`node_modules` cruft deleted | Rebuilt and retested after each change |
| C | AI provider selected: **Gemini primary, OpenRouter fallback**, Anthropic excluded (no free tier), Adaption/Momen investigated and not architecturally relied on (`docs/AI_PROVIDER_SETUP.md`) | Research-backed, not assumed |
| 4 | AI provider infrastructure: `IAiOrchestrator`, `GeminiProvider`, `OpenRouterProvider`, retry/backoff/fallback, usage tracking, daily caps, JSON schema registry (`docs/AI_ARCHITECTURE.md`) | Independently rebuilt + retested after the implementing agent's report |
| 5 | Real AI Tutor backend: `TutorService` (replaces the old always-503 `UnavailableTutor`), streaming via SSE, conversation rename/delete, user-message-persisted-before-AI-call bug fix, prompt-injection framing | Independently rebuilt + retested; **one real bug found and fixed** during verification (a hardcoded test `StorageKey` collided across test runs — fixed, confirmed stable across repeated runs) |
| 6a | Document intelligence: AI summary/keyword/concept-suggestion extraction, student review/confirm workflow, new background worker chained onto the existing extraction pipeline | Independently rebuilt + retested twice back-to-back |

## 2. Completed but with a known gap — read this carefully

**Task 6b, RAG retrieval (embeddings + hybrid full-text/semantic search, citation validation) — code is complete and the full test suite passes, but it does NOT yet have its own dedicated tests.**

What happened: the agent building this was stopped mid-task (at the user's "pause" request) *immediately before* it was about to write dedicated tests for the new `HybridDocumentContextProvider` ranking logic and the `DocumentEmbeddingWorker` resumability behavior. What it had already written had **two compile/runtime bugs** from an unfamiliar EF Core + Npgsql full-text-search API, which I (the orchestrating session) found and fixed myself after stopping the agent:
1. `EF.Functions.Rank(vector, query)` doesn't exist — the correct call is `vector.Rank(query)` (an extension method on `NpgsqlTsVector`, not a static `DbFunctions` method).
2. `EF.Functions.PlainToTsQuery(...)` was assigned to a local variable *before* the LINQ query instead of inline inside the `Select` — this forces client-side evaluation and throws at runtime. Fixed by inlining it into the query expression.

After both fixes: **build succeeds (0 errors), full test suite passes 43/43, confirmed twice in a row** (see §4). The logic itself (hybrid cosine-similarity + full-text ranking, graceful degradation when unconfigured, citation validation against actually-sent sources) was read line-by-line and looks correct — but "looks correct on inspection" is not the same as "has a dedicated test proving it." **Do not claim RAG retrieval quality is verified until dedicated tests exist for:**
- `HybridDocumentContextProvider` ranking order (embedded-and-relevant chunks should outrank irrelevant ones)
- Graceful fallback to full-text-only when the orchestrator is unconfigured or embedding fails
- Chunks embedded under a stale `EmbeddingModel` being excluded from the semantic path
- `DocumentEmbeddingWorker` resumability (claim → partial batch → release → claim again, no duplicate work)

This is the very next thing to do on resume — see §6, step 1.

## 3. Not started at all

- **Task 7** — AI-powered assessment generation (MCQ/true-false/short-answer, difficulty/mastery-aware), AI flashcard generation. No code exists for either.
- **Task 8** — AI explanations layered on the deterministic knowledge-gap engine; AI-assisted study planner recommendations. (The deterministic `ILearningRecommendationService`/`CurriculumService` already existed pre-Phase-3 and is untouched — only the *AI-explanation* layer is missing.)
- **Task 9** — A dedicated security-verification test pass (cross-user access attempts, prompt-injection adversarial inputs, malformed uploads, excessive-request handling) specifically exercising the new AI surface end-to-end. Meaningful security properties are already enforced in the code that exists (see `docs/SECURITY.md`), but there is no dedicated adversarial test suite yet.
- **Task 10** — `CLAUDE.md`, `PHASE3.md`, and a `README.md` update do not exist yet. (`docs/TECHNICAL_AUDIT.md`, `docs/AI_ARCHITECTURE.md`, `docs/AI_PROVIDER_SETUP.md`, `docs/RAG_ARCHITECTURE.md`, `docs/SECURITY.md` are done.)
- **Task 11 — the entire frontend.** Zero frontend files have been touched. `TutorPage.tsx` still shows whatever its pre-Phase-3 state was; none of the new backend endpoints (streaming turns, conversation rename/delete, document intelligence, concept confirmation) are wired into any UI. The Smart Documents, Adaptive Exams, Knowledge Map, Study Planner, Flashcards, Dashboard, and Analytics pages are all still exactly as they were at the start of this session.
- **The full signature workflow (spec §18) cannot be demonstrated end-to-end yet** — the backend pieces for steps 1–16 mostly exist, but step 17 (generate flashcards/practice questions) has no backend yet, and *no step is reachable from the UI* since no frontend work has happened.

## 4. Latest build & test results (verified directly, just before this checkpoint)

```
dotnet build backend/NeuroLearn.sln -c Release
  → Build succeeded. 0 Errors. 1 Warning (CS0649, an unused test field — cosmetic, from the interrupted task).

dotnet test backend/NeuroLearn.sln -c Release   (NEUROLEARN_TEST_POSTGRES set to the local test DB)
  → Run 1: Passed! Failed: 0, Passed: 43, Skipped: 0, Total: 43
  → Run 2: Passed! Failed: 0, Passed: 43, Skipped: 0, Total: 43   (re-run specifically to catch DB-state flakiness; none found)
```

Frontend build/tests were **not** re-run this session (no frontend changes were made) — last known-good state is what Stage A's audit already confirmed (typecheck/lint/build/7 unit tests/`npm audit` all clean).

## 5. Blockers / credentials required

- **`GEMINI_API_KEY`** — required for *any* live AI feature to produce a real response instead of a 503 "not configured." Not obtained yet. Exact steps to get one: `docs/AI_PROVIDER_SETUP.md`. No live AI call has been made this entire session — everything is verified against mocked provider doubles, by design, since no key exists.
- **`OPENROUTER_API_KEY`** (optional fallback) — same situation, not required to get started.
- No paid billing has been enabled anywhere. No sponsor credit (Adaption) has been obtained or relied upon.
- **Local PostgreSQL password**, for reference, on *this* machine only: `neurolearn_dev_local_only` (service `postgresql-x64-17`, port 5432, test database `neurolearn_test`). This is a throwaway local-dev-only password, not a real secret — but if you resume on a **different machine**, PostgreSQL 17 + the `neurolearn_test` database won't exist there yet; see §6.

## 6. Exact steps to resume

**If resuming on this same machine:** PostgreSQL 17 and .NET 10 SDK are already installed and running — skip straight to step 1.

**If resuming on a different machine** (e.g. "from home" on a laptop): first `git pull` this commit, then:
1. Install .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10` or https://dotnet.microsoft.com/download/dotnet/10.0) — `backend/global.json` pins the exact version, so `dotnet build` will fail loudly with `NETSDK1045` and a clear ask if it's missing, rather than silently misbehaving.
2. Install PostgreSQL 17 (`winget install PostgreSQL.PostgreSQL.17` — note: the EDB download CDN returned a 403 to winget's own downloader on this machine; if that happens again, download the installer directly with `curl -L -A "Mozilla/5.0" -o pg17.exe https://get.enterprisedb.com/postgresql/postgresql-17.12-4-windows-x64.exe` and run it with `--mode unattended --unattendedmodeui minimal --superpassword <your-choice> --servicename postgresql-x64-17 --serverport 5432 --disable-components pgAdmin,stackbuilder`).
3. Create the test database: `psql -U postgres -h localhost -c "CREATE DATABASE neurolearn_test;"`.
4. Set `NEUROLEARN_TEST_POSTGRES` to `Host=localhost;Port=5432;Database=neurolearn_test;Username=postgres;Password=<your-password>` before running `dotnet test`.

**Then, regardless of machine:**
1. **First priority**: fix the RAG test gap from §2. Read `HybridDocumentContextProvider.cs` and `DocumentEmbeddingWorker` (in `Documents.cs`) — both already work, they just need tests. Write them, confirm 43+N/43+N green twice in a row (the project's established verification bar this session), then mark Task 6 fully complete.
2. Move to Task 7 (AI assessment + flashcard generation) — the pattern to follow is identical to how Task 6a (document intelligence) was built: a new `IQuizGenerationService`/`IFlashcardGenerationService` implementation using `IAiOrchestrator.GenerateAsync` with a new registered JSON schema, strict validation of the structured output, integration with the **existing** `AssessmentService`/flashcard-deck APIs (don't bypass their validation — the deterministic engine stays the source of truth for scoring).
3. Task 8 (knowledge-gap AI explanations + study planner AI).
4. Task 9 (dedicated security/adversarial test pass).
5. Task 11 (frontend) — likely the largest remaining chunk. Start with the AI Tutor page (persistent conversations, streaming, markdown rendering, citations) since its backend has been ready since Task 5; then Documents (intelligence status, concept confirmation UI); then Assessments/Flashcards/Knowledge Map/Planner once Tasks 7–8 land.
6. Task 10 (finish `CLAUDE.md`, `PHASE3.md`, `README.md` update) and the final engineering report — do this last, once there's more to honestly report.

## 7. Rough completion estimate

Weighting P0 items (spec §25) most heavily: **roughly 35% of total Phase 3 scope complete.** Backend AI core (provider infrastructure, tutor, document intelligence, RAG) — the hardest architectural piece — is done; the largest remaining efforts are the entire frontend integration (Task 11) and the two un-started backend feature areas (Tasks 7–8). Based on the pace observed this session (roughly 2.5–3 hours of actual implementation time for Tasks 4–6), a reasonable estimate for the remaining work is **8–14 hours of focused development time** — not calendar time — split roughly as: 1 hour (RAG test gap) + 2–3 hours (assessment/flashcard generation) + 1–2 hours (knowledge-gap/planner AI) + 1–2 hours (security test pass) + 4–6 hours (frontend across all pages) + 1 hour (docs/final report). This is an estimate, not a commitment — frontend integration in particular tends to surface unplanned issues once real browser testing starts.

## 8. What NOT to redo

Everything in §1 is verified — don't re-implement or second-guess it without a concrete reason (a new failing test, a new audit finding). In particular: `IAiProvider`/`IAiOrchestrator`/`IDocumentContextProvider` are **locked interfaces** that later work depends on — extend behind them, don't redesign them.
