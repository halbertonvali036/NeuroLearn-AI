# AI Architecture

All AI integration is server-side only. No provider API key, prompt, or raw provider response ever reaches the frontend — the frontend only ever talks to NeuroLearn's own `/api/v1/...` endpoints.

## Layering

```
Feature services (ITutorService, IQuizGenerationService, IFlashcardGenerationService, ILearningRecommendationService, IDocumentIntelligenceService)
            │  (ownerId, feature-specific inputs — these layers know about students, concepts, documents)
            ▼
      IAiOrchestrator          ← the ONLY thing feature services talk to for model inference
            │  (ownerId, AiPrompt, CancellationToken)
            ▼
      IAiProvider (×N, priority-ordered: Gemini → OpenRouter)
            │
            ▼
   Gemini / OpenRouter HTTP APIs
```

Feature services never call `IAiProvider` directly, and never see provider-specific request/response shapes. This is what makes the provider swappable (a third provider — e.g. a sponsor credit — only needs one new `IAiProvider` implementation) and what makes automated testing of feature logic possible without any network access (inject a fake `IAiOrchestrator`).

## Core contracts (`NeuroLearn.Application/AiContracts.cs`)

- **`AiPrompt(Instruction, UserText, UntrustedSources, SchemaName)`** — `Instruction` is the only trusted system-level text. `UntrustedSources` (retrieved document chunks, student-pasted text) are always passed as explicitly delimited untrusted content, never concatenated into `Instruction` — this is the main prompt-injection defense (see `docs/SECURITY.md`). `SchemaName` selects a registered structured-output schema (`IAiJsonSchemaRegistry`); an unregistered name just produces plain chat text.
- **`IAiProvider`** — one per upstream API (`GeminiProvider`, `OpenRouterProvider`). Exposes `GenerateAsync` (single response), `StreamAsync` (SSE deltas), `EmbedAsync`, plus `SupportsStreaming`/`SupportsEmbeddings` capability flags and `IAiProviderAvailability.IsConfigured` (true only when its own API key env var is present).
- **`IAiOrchestrator`** (impl: `AiOrchestrator`) — the resilient façade. Per call: picks the first configured provider in priority order, enforces `AiSettings.TimeoutSeconds` via a linked `CancellationTokenSource`, retries bounded by `AiSettings.MaxRetries` with exponential backoff + jitter on transient failures only (`RateLimited`/`Timeout`/`ProviderUnavailable`), falls back to the next provider on exhaustion, and **never** retries `Unauthorized`/`InvalidRequest`. Before attempting anything, enforces a per-user daily cap (`AiProviderOptions.DailyRequestLimitPerUser`, default 200) by counting that user's `AiRequests` rows for the current day. After every top-level call — success or final failure — writes exactly one `AiRequest` usage row (`OwnerId`, `Provider`, `Model`, `Status`, `InputTokens`, `OutputTokens`).
- **`AiErrorKind`** / **`AiProviderException`** — every provider-specific HTTP failure (401/403, 429, timeout, 400, other 5xx/network) is normalized into one of `Unauthorized | RateLimited | Timeout | InvalidRequest | ProviderUnavailable | Unknown` before it reaches orchestration or feature-service code.

## Providers

| Provider | File | Chat | Streaming | Embeddings | Structured output |
|---|---|---|---|---|---|
| Gemini (primary) | `NeuroLearn.Infrastructure/GeminiProvider.cs` | ✅ `generateContent` | ✅ `streamGenerateContent` (SSE) | ✅ `embedContent` (`gemini-embedding-001`) | ✅ native `responseSchema` |
| OpenRouter (fallback) | `NeuroLearn.Infrastructure/OpenRouterProvider.cs` | ✅ `/chat/completions` | ✅ SSE | ❌ throws `ProviderUnavailable` | best-effort only (free models have inconsistent JSON-mode support) |

Both read their API key directly from configuration (`GEMINI_API_KEY`, `OPENROUTER_API_KEY` — see `docs/AI_PROVIDER_SETUP.md`) via the **request header** (`x-goog-api-key` for Gemini), never a query string — query strings get logged by the default `HttpClientFactory` logging handler, which would otherwise leak the key.

## Configuration surface

Non-secret settings bind from the `AI` section (`AiProviderOptions`, validated on startup): `Model`, `FallbackProvider`, `FallbackModel`, `EmbeddingModel`, `TimeoutSeconds` (5–120s), `MaxRetries` (0–3), `DailyRequestLimitPerUser`. Secrets (`GEMINI_API_KEY`, `OPENROUTER_API_KEY`) are read directly as top-level environment variables, deliberately outside the `AI` section, so they can never accidentally end up logged alongside the rest of options binding or committed into `appsettings.json`.

## Unavailable state

If no provider has a configured key, `IAiOrchestrator.IsConfigured` is `false` and every `GenerateAsync`/`StreamAsync`/`EmbedAsync` call throws `AiProviderException(ProviderUnavailable, ...)` immediately, with zero HTTP attempts. Feature services (e.g. `TutorService`) map this to a `503 ProblemDetails` with an explicit "AI provider is not configured — no inference was performed" message. The app never fabricates a response in this state.

## Extending with another provider (e.g. a sponsor credit)

Implement `IAiProvider` + `IAiProviderAvailability` against the new API, register it via `AddHttpClient<T>()` in `Program.cs` in priority order alongside Gemini/OpenRouter. No other layer changes — `IAiOrchestrator` and every feature service are provider-count-agnostic.

## Downstream pieces (built on top of this layer)

- **AI Tutor** (`ITutorService`) — see `PHASE3.md` for context-assembly details (concept/mastery/document retrieval, language/accessibility preferences, prompt-injection framing for retrieved content).
- **RAG / document retrieval** — see `docs/RAG_ARCHITECTURE.md`.
- **Quiz/flashcard generation, learning recommendations** — layered the same way: feature service → `IAiOrchestrator` → structured-output schema → deterministic validation before anything touches the database (generated content never bypasses the existing `AssessmentService`/mastery-scoring validation).
