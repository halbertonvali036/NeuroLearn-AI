# Phase 3 Progress — Final Status

**Updated:** 2026-12-12, commit `505a082` on `main`, pushed to `origin/main`.

This file tracked progress across two sessions (one paused and resumed). All planned Phase 3 tasks are now complete. See [`PHASE3.md`](../PHASE3.md) for the full report — this file keeps the detailed task-by-task history and the specific bugs/lessons found along the way, useful if picking this project back up for a next phase.

## All tasks complete

| # | Task | Status |
|---|---|---|
| A–C | Audit, stabilization, provider selection | Done, verified |
| 4 | AI provider infrastructure | Done, verified |
| 5 | Real AI Tutor backend | Done, verified |
| 6 | Document intelligence + RAG pipeline | Done, verified (including the dedicated test coverage that was still missing at the first checkpoint) |
| 7 | AI quiz + flashcard generation | Done, verified |
| 8 | Knowledge-gap + study-plan AI explanations | Done, verified |
| 9 | Security/adversarial test pass | Done, verified |
| 11 | Frontend: AI Tutor (streaming chat) | Done, verified |
| 12 | Frontend: Documents AI (analysis + concept confirm) | Done, verified |
| 13 | Frontend: Assessment + Flashcard AI generation | Done, verified |
| 14 | Frontend: Knowledge Map + Planner AI explanations | Done, verified |
| 10 | Documentation + final report | Done — see `PHASE3.md`, `CLAUDE.md`, `docs/AI_ARCHITECTURE.md`, `docs/AI_PROVIDER_SETUP.md`, `docs/RAG_ARCHITECTURE.md`, `docs/SECURITY.md`, `docs/TECHNICAL_AUDIT.md` |

Final numbers: **73 backend tests** (up from 16 at handover), **10 frontend unit tests** (up from 7), 0 build warnings, 0 known dependency vulnerabilities (NuGet or npm).

## Real bugs found and fixed during this phase (not left undiscovered)

1. **Hardcoded non-unique test value** (`StorageKey = "x"`) collided across repeated runs of the shared persistent test database — found by simply re-running the test suite after a fork reported success, not by the fork itself.
2. **Two EF Core/Npgsql full-text-search API misuses**: `EF.Functions.Rank(vector, query)` isn't a real method (it's `vector.Rank(query)`, an extension method on `NpgsqlTsVector`); `EF.Functions.PlainToTsQuery(...)` assigned to a local variable before a LINQ query forces client-side evaluation and throws — it must be called inline inside the query expression. Found by rebuilding after a fork was interrupted mid-task by a session rate limit, not by the fork completing normally.
3. **Claim-based worker test treating "nothing claimable right now" as fatal** — `DocumentEmbeddingWorker.RunOne()` returning `false` doesn't mean no job will ever be claimable again; another test class's own concurrently-running worker instance can be holding every claimable row's lease at that exact moment (xUnit parallelizes test classes by default). Found by a *later* fork, while verifying its own unrelated work, not anticipated in advance.
4. **A rate-limit incident**: two forked agents dispatched in parallel both hit a shared session API usage limit and were cut off mid-task, including mid-edit on a shared file (`Card`'s migration, touched by both the RAG-test fork and the quiz/flashcard-generation fork at the same time). Recovered by inspecting `git status`/rebuilding directly rather than relaunching — found the actual state was further along than the failure message suggested, fixed the one real compile/runtime bug that had been left behind, and resumed with single (non-parallel) agent dispatches for the rest of the session.

**The throughline**: every one of these was caught by independently re-running build/test after a reported completion, never by trusting a report at face value. This is now written into `CLAUDE.md` as a standing rule for this repo.

## What's genuinely still open

See `PHASE3.md`'s "Known limitations and deferred work" section — in short: no live AI credential has ever been used (everything is verified against mocks), no pgvector in this dev environment (documented, architected around), no OCR, `Question` doesn't carry a `SourceReference` field the way `Card` now does, streaming tutor replies don't include citations (a real Gemini API constraint, not a bug), and the Playwright browser suites weren't re-run this phase.
