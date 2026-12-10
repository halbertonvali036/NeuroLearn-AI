# NeuroLearn AI

Team Inception · Ryze Hacks 2026

NeuroLearn AI is an adaptive learning workspace. A student takes a short diagnostic, sees which concepts need attention, plans and practices those concepts, then measures the change. This repository is a standalone, frontend-only demo with fictional records.

## Run locally

Use Node.js **22.12+** and npm.

```sh
npm ci
npm run dev
```

Open the address printed by Vite (usually `http://localhost:5173`). The public site is at `/`; enter the demo workspace at `/app`. No environment variables or accounts are required.

## Try the hackathon workflow

1. Open **My Subjects → Computer Science → Open diagnostic**. Leave the difficulty at **Standard** and begin.
2. Answer the first five questions. To see a specific mastery change, choose `4`, `The else block runs`, `2`, `To give a reusable operation a name`, then `9`. The score is **60%**, and Loops falls to **17% mastery**.
3. Open **View Knowledge Map**. Select **Loops** and try the graph or accessible list. In **Study Planner**, the recommended practice list reflects the new mastery. Switch to **Weekly** to generate blocks around existing tasks.
4. From the Loops details, choose **Ask AI Tutor**, then **Give me a starting hint**. The deterministic reply uses the Loops context. Choose **Start focused practice on Loops** and answer `3`, `12`, then `3 times`.
5. At **100%** accuracy, Loops reaches **50% mastery**. Confirm it on the map and view the recorded practice session in **Overview** and **Learning Analytics**.

To start over, use **Settings → Reset demo data → Restore demo fixtures**.

## Checks

```sh
npm run typecheck
npm run lint
npm test
npm run build
npx playwright install chromium
npm run test:browser
```

`npm run preview` serves the built frontend locally. See [PHASE1.md](PHASE1.md) for the implementation report, test coverage, demo limitations and planned ASP.NET Core API.

## Project layout

| Path | Responsibility |
| --- | --- |
| `src/app/` | App shell, shared local workspace, theme and language preferences |
| `src/components/` | Brand and reusable shadcn-style/Radix UI primitives |
| `src/features/` | Public, student and teacher pages grouped by feature |
| `src/domain/` | Typed domain models, mastery, scoring, scheduling, prerequisite ordering and metrics |
| `src/data/` | Fictional subject, question, activity and classroom fixtures |
| `src/services/` | Demo repositories and gateways; separate API and transport types for Phase 2 |
| `src/styles.css` | Design tokens, layout, responsive and accessibility styles |
| `tests/` | Unit tests and Playwright Chromium checks |

Authentication is a browser-local profile demo. Tutoring and document enrichment use deterministic fixtures, and uploaded file bytes are not persisted. Use fictional names and materials. No backend, inference provider, email delivery or deployment is configured.
