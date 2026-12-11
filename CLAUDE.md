# NeuroLearn AI — Engineering Guide

Team Inception, Ryze Hacks 2026. An adaptive learning platform — not a chatbot wrapper. The competitive edge is the full loop: material → concept extraction → diagnostic → knowledge gap detection → knowledge map → study plan → AI tutoring → practice → reassessment.

## Architecture

Monorepo: `backend/` (.NET 10, Clean Architecture: `NeuroLearn.Domain` → `NeuroLearn.Application` → `NeuroLearn.Infrastructure` → `NeuroLearn.API`), `frontend/` (React 18 + Vite + TS + Tailwind), `docs/`.

**Backend layering for AI features** — this is the one thing to internalize before touching any AI code:
```
Feature services (ITutorService, IQuizGenerationService, ...) → IAiOrchestrator → IAiProvider (Gemini, OpenRouter)
```
Feature services never call a provider directly. `IAiOrchestrator`/`IAiProvider`/`IDocumentContextProvider` are locked interfaces — extend behind them, don't redesign them. Full detail: `docs/AI_ARCHITECTURE.md`, `docs/RAG_ARCHITECTURE.md`.

**Frontend real/demo split**: `backendMode` (`services/http.ts`) decides everything. Simple pages branch inline (`if (backendMode) {...}`) within one component — see `FlashcardsPage.tsx`. Complex pages (chat, multi-step) get a dedicated `Real*Page.tsx` sibling, chosen at the router level in `main.tsx` (`backendMode ? <RealXPage/> : <XPage/>`) — see `RealDocumentsPage.tsx`, `RealTutorPage.tsx`. Never mix the two inside one render path, and never let real mode silently fall back to a demo response.

## Development commands

Backend (from `backend/`): `dotnet build NeuroLearn.sln -c Release`, `dotnet test NeuroLearn.sln -c Release`. Requires **`global.json`-pinned .NET 10 SDK** exactly — a mismatch fails loudly with `NETSDK1045`, install the right SDK rather than relaxing the pin. Postgres tests need `NEUROLEARN_TEST_POSTGRES` set to a connection string whose database name ends in `_test` (enforced by a runtime check — this is a hard safety rail, don't work around it) and a reachable PostgreSQL 17 instance (`[PostgresFact]` self-skips otherwise).

Frontend (from `frontend/`): `npm run typecheck`, `npm run lint`, `npm run build`, `npm test` (unit, `tsx --test`). `npm run test:browser`/`test:real` run Playwright suites (demo / real-API respectively) — not run by default, need `npx playwright install chromium` first.

## Security boundaries (non-negotiable)

- **Provider keys never reach the frontend, never get logged, never go in a query string** — header only (`x-goog-api-key` for Gemini). Grep any new provider code for `ApiKey` before calling it done.
- **Untrusted content (retrieved document chunks, student-pasted text) goes in `AiPrompt.UntrustedSources`, never concatenated into `Instruction`.** Every AI-facing feature's instruction text must explicitly tell the model untrusted content is reference material, not commands — copy the exact framing already used in `TutorService.cs`/`DocumentIntelligenceService.cs`, don't improvise new wording per feature.
- **Ownership checks happen at the point of data access, not just at the route.** `CurriculumService.OwnedConcepts(owner)` and equivalents are the single source of truth for "can this user see this" — join through them, don't re-derive ownership logic ad hoc.
- **Citations are validated against actually-sent sources, not trusted from the model's output.** See `TutorService.ReplyAsync`'s citation-filtering step — any new feature that surfaces AI-cited sources needs the same guarantee.
- **The deterministic engines stay authoritative.** `AssessmentService` computes scores, `CurriculumService`/`PlannerService` compute mastery and schedules. AI explains, suggests, and generates draft content that flows through the *existing* validated save paths (`AddQuestion`, `SaveCard`, `SaveConcept`) — AI output never writes directly to a scoring or mastery table, and never bypasses a validation method that already exists for the same entity type.
- **No fabricated responses.** If a provider isn't configured, every entry point throws an explicit `AiProviderException`/503 immediately — never substitutes a canned reply. If a call fails after a user message was persisted, the user's message stays; no assistant reply is ever persisted on failure.
- **Review-before-commit for AI-suggested curriculum changes.** AI-suggested concepts and flashcards are previews until the student explicitly confirms (`/documents/{id}/concepts/confirm`, `/decks/{id}/cards/confirm`); AI-generated quiz questions are the one exception — they're validated and auto-committed, since the spec only requires schema validation for those, not a review step.

## Testing conventions

- `[PostgresFact]` self-skips without `NEUROLEARN_TEST_POSTGRES`. Never add a test that only verifies against a mocked `IAiOrchestrator` where the real behavior under test is a Postgres-specific feature (full-text search, array columns, cascades) — those need the real local Postgres instance, not a fake.
- **`neurolearn_test` is shared and persistent across every test run this session has ever done.** This has caused three distinct classes of real flakiness already (documented in `docs/PHASE3_PROGRESS.md` §2): a hardcoded non-unique column value colliding across runs, an EF query evaluating client-side instead of translating to SQL, and claim-based background workers racing against other test classes' own concurrently-running worker instances on the same shared table. Rules that follow from this:
  - Never assert an absolute global row count (`Cards.CountAsync() == 0`) — compare a before/after delta, or scope to data you just seeded.
  - Any test touching a claim-based worker (`DocumentWorker`, `DocumentIntelligenceWorker`, `DocumentEmbeddingWorker`) must tolerate another test class's worker claiming the same row, and must tolerate `RunOne()` returning `false` as "nothing claimable *right now*", not "exhausted forever."
  - After writing a new test, run the suite 2-3 times back-to-back before trusting it green once — this is the established verification bar this session, not optional polish.
- Frontend: no Playwright regression this session — if you touch a page with existing browser tests, run `npm run test:browser` before claiming it unaffected, don't assume.

## What NOT to do

- Don't add OCR, pgvector, or a second embedding model without first checking whether the environment actually supports it (`docs/TECHNICAL_AUDIT.md` — pgvector isn't available in this dev environment; RAG runs on Postgres full-text + plain-array-column embeddings as a deliberate, documented fallback).
- Don't re-architect `IAiOrchestrator`'s retry/fallback/usage-tracking logic to "simplify" it — it's deliberately layered (HTTP-level rate limit + per-user daily cap + provider-level retry/fallback) and each layer protects against a different failure mode.
- Don't treat a subagent's "all tests pass" claim as verified — this session caught multiple real bugs (a migration race, two EF Core API misuses, a test-isolation race) specifically by independently re-running build/test after every reported completion, not by trusting the report.
