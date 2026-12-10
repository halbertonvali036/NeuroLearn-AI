# NeuroLearn AI

**Team Inception · Ryze Hacks 2026**

An adaptive learning workspace: take a diagnostic, see the evidence behind concept mastery, schedule targeted practice, and measure the results. The React workspace runs either as the original local demo or against the ASP.NET Core API with PostgreSQL.

| Path | Purpose |
| --- | --- |
| [`frontend/`](frontend/) | React, Vite, TypeScript, Galaxy sidebar, demo and HTTP modes, Playwright |
| [`backend/`](backend/) | .NET 10 solution, REST API, domain rules, Identity, EF Core, PostgreSQL migrations and xUnit |
| [`docs/SETUP.md`](docs/SETUP.md) | Local database, migrations, API configuration, tests and deployment preparation |
| [`PHASE2.md`](PHASE2.md) | API coverage, adaptive formula, verification and deferred work |
| [`docs/PHASE1.md`](docs/PHASE1.md) | Historical frontend implementation report |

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

Real mode requires a private account and does not fall back to demo data. PDF/TXT text extraction uses PdfPig and UTF-8 decoding. AI inference, OCR, and embedding generation are not connected.
