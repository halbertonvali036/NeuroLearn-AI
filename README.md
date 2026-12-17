# NeuroLearn AI

**Ryze Hacks 2026 · Team Inception · Vali Valibayli & Ramiz Abdullayev**

[Open NeuroLearn AI](https://neurolearn-ai-nine.vercel.app) · [API readiness](https://neurolearn-api-gpf9.onrender.com/health/ready) · [Local setup](docs/SETUP.md)

**Two students finish the same lesson. Should they get the same homework?** One can trace a loop, while the other still expects a variable to keep its original value after reassignment. Giving both students the same exercise at the same pace can leave one waiting and the other struggling.

NeuroLearn AI helps students decide what to practice next. Teachers can see which concepts need attention across a classroom and assign follow-up work.

## Try it as a judge

The API runs on **Render Free**. After inactivity, the first request can take a minute or longer. Open the readiness link first and wait for `ready` before signing in. Use the fictional accounts supplied privately by the team in separate browser profiles. A fresh registration starts with a separate workspace and does not grant teacher access. For an offline walkthrough, use the local demo below.

1. **Student dashboard → Smart Documents.** Open the binary-search note. Compare the extracted text with the summary and suggested concepts.
2. **AI Tutor.** Select the ready document. Ask “Why must an array be sorted for binary search? Quote the definition in my note.” Follow any verified source link and reopen the conversation to check the saved messages.
3. **Adaptive Exams.** Choose Computer Science. In the recorded example, the student correctly identifies the sorting requirement but answers `4` when asked to update `x = 4` with `x = x + 3`. The feedback explains why the new value is `7`. The diagnostic uses the existing curriculum question bank. Completing it updates the student's evidence.
4. **Knowledge Map → Study Planner.** Select Loops and inspect its Variables prerequisite. Compare the overall score with each concept's mastery. Inspect the recommended practice and scheduled blocks, then open focused practice for Variables. Generating new blocks changes the schedule.
5. **Teacher Portal.** Open the Computer Science classroom and inspect the roster, progress and concepts needing attention. Compare the assignment “Trace a loop by hand” with the student's inbox. New assignments notify accepted learners through SignalR; periodic synchronization also covers reconnects.

The recorded workflow uses fictional data. To preserve the shared example, use a separate workspace for new attempts or uploads. Use only non-sensitive material.

## What makes the workflow adaptive?

The tutor can explain an answer. The learning engine separately uses scored attempts, previous evidence and prerequisite relationships to guide practice. Two consecutive correct or incorrect answers adjust the target difficulty within bounds. The question bank and prerequisite coverage constrain which question appears next. Finishing an assessment updates mastery history. The planner uses that history and available time to schedule practice around existing tasks.

An incorrect variable update can therefore lead to a prerequisite review before another loop exercise. Mastery scores are estimates from practice evidence. We have not measured long-term learning gains.

## Technology and AI disclosure

- **Client:** React, TypeScript, Vite, TanStack Query, React Flow and i18next on Vercel. English, Spanish and Turkish interfaces, reading tools, flashcards and a focus timer support individual study.
- **Server:** ASP.NET Core on .NET 10, Identity, EF Core and PostgreSQL. Server-sent events stream tutor text; SignalR handles classroom notifications. The server owns grading, access checks, mastery updates and scheduling.
- **Models:** Groq `openai/gpt-oss-120b` is the primary default; OpenRouter `recursive/flint-v1.1:free` is the fallback default. Gemini `gemini-2.5-flash` and `gemini-embedding-001` are optional when configured. Actual provider availability and model selection depend on server configuration.
- **Grounding:** Document retrieval combines PostgreSQL text ranking with embeddings when available. The tutor receives selected excerpts and learning context. A quote must match a retrieved source before the app links it. Verification is best effort; a response may have no citation. Conversation text persists, while citation chips are session-scoped. Check explanations against the original material.
- **Limits:** The default Free allowance is 30 AI requests per UTC day. Server-wide, account and upstream provider limits can reduce availability. A document question can consume multiple requests for retrieval, answering and citation verification. Rate limits, timeouts and cold starts can delay or interrupt AI output. Existing question-bank practice and mastery calculations do not require a model response.
- **AI-assisted development:** Claude Code and OpenAI coding assistance were used for implementation, debugging, testing, documentation and demo production. The English demo voice is synthetic. The video uses edited application captures and a labeled replay of real tutor server output. The project uses existing models; the team did not train a foundation model.

## Repository guide

| Path | Purpose |
| --- | --- |
| [`frontend/`](frontend/) | React, Vite, TypeScript, Galaxy sidebar, demo and HTTP modes, Playwright |
| [`backend/`](backend/) | .NET 10 solution, REST API, domain rules, Identity, EF Core, PostgreSQL migrations and xUnit |
| [`docs/SETUP.md`](docs/SETUP.md) | Local database, migrations, API configuration, tests and deployment preparation |
| [`docs/ADMIN_PANEL.md`](docs/ADMIN_PANEL.md) | Administration portal at `/admin`: roles, provisioning, audit trail, settings and verification |
| [`PHASE2.md`](PHASE2.md) | API coverage, adaptive formula, verification and deferred work |
| [`PHASE3.md`](PHASE3.md) | Real AI Tutor, RAG, generation, knowledge-gap/plan explanations — architecture and verification |
| [`docs/PHASE1.md`](docs/PHASE1.md) | Historical frontend implementation report |
| [`CLAUDE.md`](CLAUDE.md) | Engineering conventions, security boundaries and verification rules for working in this repo |

## Quick start

**Local demo** — Node.js 22.12+:

```sh
cd frontend
npm ci
npm run dev
```

Open the Vite address. Demo mode uses fictional browser-local records. Start at **My Subjects → Computer Science → Open diagnostic**.

**PostgreSQL workspace** — .NET 10 SDK, PostgreSQL 18 (or compatible supported version), and Node.js 22.12+:

1. Follow [local database setup](docs/SETUP.md#local-postgresql) and set a unique signing key and PostgreSQL connection string outside Git.
2. Restore the EF tool, run `dotnet ef database update --project NeuroLearn.Infrastructure --startup-project NeuroLearn.API` from `backend/`, then run the API.
3. Start the frontend with `VITE_API_MODE=real` and `VITE_API_BASE_URL=http://127.0.0.1:5080`. For the loopback example, open `http://127.0.0.1:5173`.
4. Register, enter **My Subjects**, and copy **Computer Science** or create a subject, add a concept, and author a question. Complete a diagnostic and review **Knowledge Map**, **Study Planner**, and **Learning Analytics**.

Development API reference: `http://127.0.0.1:5080/swagger`. Health endpoints: `/health/live` and `/health/ready`.

Real mode requires a private account and does not fall back to demo data. PDF/TXT text extraction uses PdfPig and UTF-8 decoding.

For live AI, configure a supported provider on the server only. Never publish credentials or place them in `VITE_*` variables. See [provider setup](docs/AI_PROVIDER_SETUP.md). Scanned PDFs use Tesseract and Poppler within page and time limits.

## Verification

In `frontend/`, run `npm test`, `npm run lint`, `npm run build` and `npm run test:browser`. For `npm run test:real`, start a separate local API and allow the test origin. In `backend/`, run `dotnet test NeuroLearn.sln`. See [setup](docs/SETUP.md) for disposable PostgreSQL test databases. Set `NEUROLEARN_TEST_TESSERACT` and `NEUROLEARN_TEST_PDFTOPPM` for OCR tests. Never point integration tests at production.
