# NeuroLearn AI — Phase 3 report

**Team Inception · Ryze Hacks 2026**

**Repository:** [halbertonvali036/NeuroLearn-AI](https://github.com/halbertonvali036/NeuroLearn-AI) · [`main`](https://github.com/halbertonvali036/NeuroLearn-AI/commits/main/) · commit `505a082`

Phase 3 took over an existing Phase 1/2 codebase, audited it against its own handover claims, and added a complete, provider-independent AI layer on top of the pre-existing deterministic adaptive-learning engine: a real AI Tutor, document-grounded retrieval, AI-generated practice content, and natural-language explanations of the engine's own decisions — all gated behind explicit review/confirm steps where the spec requires one, and all falling back to an honest "not configured" state rather than a fabricated response.

## Stage A — Audit

Before any implementation, the handover report (16 backend tests, 7 frontend tests, builds/lint clean, no vulnerabilities) was independently re-verified rather than assumed. Findings in [`docs/TECHNICAL_AUDIT.md`](docs/TECHNICAL_AUDIT.md): the repository, commit, and architecture claims checked out; two environment gaps blocked verification (.NET 10 SDK and PostgreSQL were absent) and were resolved locally (SDK installed, pinned via `backend/global.json`; PostgreSQL 17 installed after working around a winget/CDN issue); dead root-level `src/`/`tests/`/`dist/`/`node_modules` left over from an earlier restructure were removed. Once resolved, all 16 backend tests and the frontend suite passed as claimed.

## Stage B/C — Stabilization and provider selection

No critical defects required stabilization beyond the environment gaps above. Provider research ([`docs/AI_PROVIDER_SETUP.md`](docs/AI_PROVIDER_SETUP.md)): **Google Gemini** selected as primary (genuine free tier, native structured JSON output, streaming, a free embeddings model), **OpenRouter** as fallback (free-tier models, no card required), **Anthropic** excluded (no free tier as of this writing; the developer's Claude Pro subscription is explicitly not an application-inference credential). Two Ryze Hacks sponsors were investigated rather than assumed usable: **Adaption** exposes a chat-completions-shaped endpoint but hackathon-participant terms aren't documented, so it isn't architecturally relied on; **Momen** is a no-code app builder, not an LLM API, and isn't relevant here.

## AI architecture

```
Feature services (ITutorService, IQuizGenerationService, IFlashcardGenerationService,
IDocumentIntelligenceService, IKnowledgeGapExplanationService, IStudyPlanExplanationService)
                              │
                              ▼
                      IAiOrchestrator  ← the only thing feature services call for inference
                              │
                              ▼
                   IAiProvider (Gemini → OpenRouter, priority-ordered)
```

Full detail in [`docs/AI_ARCHITECTURE.md`](docs/AI_ARCHITECTURE.md). The orchestrator handles retry with bounded exponential backoff, provider fallback, a per-user daily request cap, and usage tracking (`AiRequests` table) in one place, so every feature service above it is a thin, testable layer with no provider-specific code. Provider keys (`GEMINI_API_KEY`, `OPENROUTER_API_KEY`) are read server-side only, sent via request header (never a query string, which would otherwise leak into HTTP logging).

## What was built

| Feature | Backend | Frontend |
| --- | --- | --- |
| AI Tutor | `TutorService` — context-aware (mastery, prerequisites, language, document retrieval), streaming via SSE, persistent conversations (rename/delete), citation-validated, no fabricated replies on failure | `RealTutorPage.tsx` — streaming chat, markdown rendering, stop/retry, conversation management |
| Document intelligence | `DocumentIntelligenceService` — AI summary/keywords/concept suggestions, chained onto the existing extraction pipeline; concepts require explicit student confirm (`CurriculumService.SaveConcept`, never bypassed) | Document detail panel — status, summary, keywords, editable concept review/confirm |
| RAG retrieval | `HybridDocumentContextProvider` — real embeddings (Postgres array columns, no pgvector available in this environment — see [`docs/RAG_ARCHITECTURE.md`](docs/RAG_ARCHITECTURE.md)) combined with full-text search; citations validated against actually-retrieved chunks | Surfaced through the Tutor's citations and the Documents page's embedding-progress indicator |
| AI question generation | `QuizGenerationService` — validated and auto-committed through the *existing* `AssessmentService.AddQuestion` (duplicate/invalid-option detection added at the endpoint) | "Generate questions with AI" in Adaptive Exams |
| AI flashcard generation | `FlashcardGenerationService` — preview only; nothing saved until confirm | "Generate with AI" + editable preview in Flashcards |
| Knowledge-gap explanations | `KnowledgeGapExplanationService` — narrates `CurriculumService`'s existing mastery/action data, never invents a number | "Explain my recommendations" in Knowledge Map |
| Study-plan explanations | `StudyPlanExplanationService` — narrates an already-generated, already-persisted plan | "Explain this plan" in Study Planner |

## Signature workflow status

Steps 1–19 of the intended demo flow (register → subject → upload → extract → AI concepts → confirm → diagnostic → score → mastery → knowledge map → AI explanation → study plan → tutor question → grounded, cited answer → generate practice → complete it → updated mastery → dashboard) are all backed by real, tested code and are now reachable end-to-end through the UI — this is new as of this phase; at the previous checkpoint only the backend existed. **Not independently exercised in a live browser with a real AI key** (see Known limitations) — every layer is verified against real Postgres and mocked provider doubles, not a live Gemini call.

## Security

Full detail in [`docs/SECURITY.md`](docs/SECURITY.md). Highlights verified this phase, not just designed: a genuine adversarial prompt-injection test (an injected "ignore previous instructions" string in a document chunk, confirmed to land only in the untrusted-content slot of the prompt actually sent to the provider); HTTP-level cross-user rejection for every new AI endpoint; confirmation that deleting a document removes its embedded chunks and deleting a conversation makes its messages genuinely unreachable (checked by direct database query, not just a 404 on one endpoint); a scan confirming no error response leaks internal exception detail; a dedicated rate-limit policy (15/min/user) on top of the existing per-user daily AI cap.

## Verification

| Check | Result |
| --- | --- |
| .NET 10 / PostgreSQL | SDK 10.0.405 (pinned via `global.json`), PostgreSQL 17 installed locally after the audit found both missing. Both EF migrations plus three new Phase 3 migrations applied cleanly. |
| Backend build and xUnit | Release build: 0 warnings, 0 errors. **73/73 tests passing**, confirmed stable across repeated runs against the real local PostgreSQL instance (up from 16 at the Phase 2 handover). |
| Frontend quality | Strict TypeScript, ESLint, and Vite production build all pass with 0 errors. |
| Frontend automated tests | **10/10 unit tests passing** (7 pre-existing + 3 new for SSE frame parsing). Playwright browser suites (demo/real) were not re-run this phase — no regression is claimed for them beyond what the Phase 2 handover reported. |
| Dependency audit | `dotnet list package --vulnerable` (including transitive): 0 vulnerable packages across all 5 backend projects. `npm audit`: 0 vulnerabilities. |
| Live AI verification | **Not performed.** No `GEMINI_API_KEY`/`OPENROUTER_API_KEY` exists in this environment. Every AI code path is exercised against deterministic test doubles; live inference quality, latency, and actual Gemini free-tier rate limits are unverified. |

Three real bugs were found and fixed during this phase's own verification passes (not left for a future session to discover): a hardcoded non-unique test column value that collided across runs of the shared persistent test database; two EF Core/Npgsql full-text-search API misuses (`EF.Functions.Rank` isn't a real method, and `PlainToTsQuery` must be called inline inside a LINQ query, not assigned to a variable first); and a claim-based background worker test that treated "nothing claimable right now" as "exhausted forever" instead of a transient, retryable state. All three are documented in [`docs/PHASE3_PROGRESS.md`](docs/PHASE3_PROGRESS.md) with the fix reasoning, since the same classes of mistake are easy to repeat.

## Known limitations and deferred work

- **No live AI credential.** Everything above is implemented and tested against mocks; actual Gemini response quality, latency, and the real free-tier rate limits have not been observed. Obtaining `GEMINI_API_KEY` (free, no card — see `docs/AI_PROVIDER_SETUP.md`) is the one blocking step before any of this is demonstrably "live."
- **No pgvector in this environment** — confirmed unavailable, not assumed. RAG runs on a genuine hybrid (real embeddings as Postgres array columns + full-text search), architected so pgvector can be substituted on a Linux deployment target without touching the calling code.
- **No OCR** — scanned PDFs fail extraction with an explicit error rather than silently producing empty text, as before this phase.
- **Quiz questions don't carry a `SourceReference` field** the way flashcards now do — the AI is asked for one and it's discarded during parsing. A disclosed, non-breaking gap (nothing crashes or mis-persists), not fixed this phase to avoid a rushed schema change; the fix pattern is identical to how `Card.SourceReference` was added.
- **Streaming tutor replies never include citations or follow-up suggestions** — Gemini's structured-JSON mode and token streaming are mutually exclusive; the non-streaming `/tutor/turns` endpoint has both, streaming trades them for the live-typing effect. An accepted, documented product trade-off, not a bug.
- **No Docker/cloud deployment verification** this phase — out of scope per the original instruction not to deploy.
- **Playwright browser suites** were not re-run — typecheck/lint/build/unit-test coverage is current, but no new end-to-end browser verification of the AI features was performed in this phase.

## Next phase

1. Obtain `GEMINI_API_KEY`, perform a bounded live smoke test of each AI feature, and record real latency/quality/rate-limit numbers in place of the "unverified" callouts above.
2. Close the two disclosed gaps (`Question.SourceReference`, streaming citations) if a non-streaming fallback or a backend-side compromise is wanted.
3. Run the Playwright demo and real-mode suites against the now-much-larger real-mode surface.
4. If deploying, follow `docs/AI_PROVIDER_SETUP.md`'s data-handling note before enabling the free Gemini tier for real students — the free tier's training-on-data policy is a genuine, disclosed trade-off that should be a deliberate decision, not a default.
