# AI provider setup

Configure secrets on the API service in Render or in the local backend process.
Never put provider keys in Vite variables, source control, URLs or test output.

| Priority | Secret | Default model | Notes |
| --- | --- | --- | --- |
| Primary | `GROQ_API_KEY` | `openai/gpt-oss-120b` | Free-tier account, streaming and JSON schema generation |
| Fallback | `OPENROUTER_API_KEY` | `recursive/flint-v1.1:free` | Free routes only, zero-price constraints, JSON object generation |
| Disabled | `GEMINI_API_KEY` | `gemini-2.5-flash` | Requires explicit `AI__EnableGemini=true` and available free quota |

Restart the API after changing settings. A configured key indicates eligibility,
not successful inference. Check a tutor stream and a structured generation request,
then check the provider, model, result and usage in administration. A failed primary
followed by a successful fallback records the final provider for that logical call.
Test forced provider errors only in an isolated environment.

`AI__Model` and `AI__FallbackModel` override the defaults subject to `AiFreeModels`.
Keep Groq on a free account: the API cannot constrain the account billing tier.
No eligible provider means an explicit unavailable response. Without an embedding
provider, document retrieval uses PostgreSQL full-text search.

## Limits

- `AI__TimeoutSeconds`: 30 per attempt; `AI__MaxRetries`: 1.
- `AI__DailyRequestLimitGlobal`: 1,000 logical calls per UTC day.
- `AI__DailyRequestLimitPerUser`: 200; the lower applicable plan cap also applies.
- `Plan.Free.DailyAiRequests` and `Plan.Pro.DailyAiRequests` in platform settings
  default to 30 and 200. Pro is illustrative; the service has no checkout.

Only use fictional material for demonstrations. Tutor messages, selected excerpts,
and relevant learning context can be transmitted to a configured provider, including
the fallback. Review each provider's retention terms before using real student data.
