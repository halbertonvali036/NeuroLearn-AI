# AI Provider Setup

## Decision

| Role | Provider | Model(s) | Why |
|---|---|---|---|
| **Primary** | Google Gemini (`generativelanguage.googleapis.com`) | `gemini-2.5-flash` (chat/tutor/generation), `gemini-embedding-001` (RAG embeddings) | Only evaluated provider with a genuinely free tier (no card required), native structured JSON output (`responseSchema`), streaming (SSE), large context window, and a free embeddings model — all required by the spec. |
| **Fallback** | OpenRouter (`openrouter.ai`) | free-tier `:free`-suffixed chat models (e.g. Gemma/Nemotron family) | Zero-cost, zero-signup-friction fallback when Gemini's free quota is exhausted. Weaker tutoring quality than Gemini 2.5 Flash, but keeps the app answering instead of fully failing. **Does not support embeddings** — embeddings always go through Gemini. |
| **Excluded** | Anthropic Claude API | — | No free tier as of Dec 2026 (minimum $5 purchase required). The developer's Claude Pro subscription is for coding assistance only and cannot be reused as an application inference credential. Excluded per explicit instruction: no paid billing without approval. |
| **Investigated, not used** | Adaption (Ryze Hacks sponsor) | — | Real sponsor, exposes a chat-completions-shaped endpoint (`docs.adaptionlabs.ai`), but hackathon-participant credential terms aren't publicly documented. Worth requesting from the sponsor booth, but the architecture does not assume or depend on it. If obtained, it can be wired in as a third `IAiProvider` using the same interface — see `docs/AI_ARCHITECTURE.md`. |
| **Investigated, not applicable** | Momen (Ryze Hacks sponsor) | — | Confirmed real sponsor, but it's a no-code app *builder* (BaaS), not an LLM inference API. Irrelevant to backend AI provider selection. |

## Required credential: `GEMINI_API_KEY`

This is the one credential the developer must obtain before any live AI feature will respond instead of returning a clean "AI provider is not configured" 503.

1. Go to **https://aistudio.google.com/apikey** (Google AI Studio).
2. Sign in with any Google account. No credit card is required for the free tier.
3. Click **Create API key**, choose "Create key in new project" (or an existing project).
4. Copy the key (starts with `AIza...`).
5. Set it as an environment variable the backend process can read — **do not put it in `appsettings.json` or commit it anywhere**:
   - Local dev (PowerShell): `$env:GEMINI_API_KEY = "AIza..."` before running `dotnet run`, or add it to a local (gitignored) `.env`/launch profile.
   - Docker Compose: add `GEMINI_API_KEY=${GEMINI_API_KEY}` under the API service's `environment:` in `compose.yaml` and export it in your shell before `docker compose up`.
   - Railway: Project → Variables → add `GEMINI_API_KEY`.
6. Restart the API. `IAiOrchestrator.IsConfigured` becomes `true` and real AI features activate automatically — no code or config changes needed beyond the key.

### ⚠️ Free-tier data-handling caveat (read before enabling for real students)

Per Google's own terms, prompts and outputs sent through the **free** Gemini API tier "may be used to improve Google products," including human review. This is a real privacy tradeoff, not a formality:

- For the hackathon demo, this is an accepted, documented limitation (see `docs/SECURITY.md`).
- The app already minimizes what's sent (only the minimum context needed — no names, emails, or raw account identifiers are placed in prompts; see `docs/AI_ARCHITECTURE.md` for exactly what context is assembled).
- If this ever needs to go beyond a demo with real students, enabling billing on the Google Cloud project (even at near-$0 actual spend) switches Gemini to the paid-tier data policy, which does **not** train on your data. **Do not enable billing without the developer's explicit approval** — this app will keep working on the free tier until that decision is made.

## Optional fallback credential: `OPENROUTER_API_KEY`

1. Go to **https://openrouter.ai/keys**.
2. Sign in (GitHub/Google), no card required for free-tier models.
3. Create a key, copy it.
4. Set `OPENROUTER_API_KEY` as an environment variable the same way as above.

If this is not set, the orchestrator simply has one fewer fallback option — Gemini alone still works once `GEMINI_API_KEY` is set.

## Non-secret configuration (`appsettings.json` / `AI` section)

These are safe to commit (no secrets) and already follow the existing `AiProviderOptions`-bound pattern in `Program.cs`:

| Key | Default | Meaning |
|---|---|---|
| `AI:Model` | `gemini-2.5-flash` | Primary chat/generation model |
| `AI:TimeoutSeconds` | 30 | Per-request timeout before the orchestrator retries/falls back |
| `AI:MaxRetries` | 1 | Bounded retries on transient errors only (never on auth/invalid-request errors) |
| `AI:MaxDailyRequestsPerUser` | 200 | Local per-student daily cap, independent of provider-side rate limits |

See `docs/AI_ARCHITECTURE.md` for the full provider/orchestrator design and `docs/RAG_ARCHITECTURE.md` for embedding-specific configuration.
