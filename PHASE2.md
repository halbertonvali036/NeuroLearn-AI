# NeuroLearn AI — Phase 2 report

**Team Inception · Ryze Hacks 2026**

**Repository:** [halbertonvali036/NeuroLearn-AI](https://github.com/halbertonvali036/NeuroLearn-AI) · [`main`](https://github.com/halbertonvali036/NeuroLearn-AI/commits/main/)

## Structure and implementation

The original frontend, lockfile, Galaxy sidebar, styles and tests moved to `frontend/` in the existing repository. `backend/NeuroLearn.sln` contains five .NET 10 projects:

- **Domain:** learning entities and pure deterministic mastery, adaptive selection, prerequisite, scheduling, recall and timer rules.
- **Application:** validated API contracts, problem types, storage/email/token interfaces and provider-independent AI ports.
- **Infrastructure:** Npgsql/EF Core mappings and migrations, Identity stores, transactional learning/session workflows, private storage, PdfPig extraction and classroom boundaries.
- **API:** versioned REST routing, JWT authorization, cookie handling, validation, rate limits, CORS, ProblemDetails, OpenAPI and health endpoints.
- **Tests:** pure rule tests and xUnit integration tests with actual PostgreSQL, including complete assessment-to-plan workflow and host restart.

EF migrations `InitialWorkspace` and `ClassroomCurriculum` cover Identity (users, roles, normalized email, refresh families, profile/preferences), subjects/topics/concepts/prerequisites, mastery and evidence history, question options and assessment attempts/answers, study tasks/availability/activity/goals, decks/cards/reviews, focus sessions, private document jobs/sections/chunks, tutor conversations/messages and AI request metadata, notifications/audit, and classroom membership/assignments/submissions. Some requested identity and learning concepts share tables: for example, accessibility/notification preferences are settings on the preferences row and assessment results are authoritative attempt snapshots.

## API capabilities

All application routes below are prefixed by `/api/v1`. Path parameters and request DTOs are discoverable via development OpenAPI `/openapi/v1.json` and `/swagger`.

| Area | Implemented routes and behavior |
| --- | --- |
| Authentication | `/auth/register`, `/login`, `/refresh`, `/logout`, `/logout-all`, `/me`, `/change-password`, `/forgot-password`, `/reset-password`, `DELETE /auth/account` (paths below `/auth`). |
| Workspace | `/workspace`, `/profile`, `/preferences`, `/study-availability`; preferences include `en`, `az`, `tr` and a time zone. |
| Curriculum | `/subjects` CRUD, archive, topic create/update/list, concept CRUD, paths, progress, graph/list view, question creation, and `/subject-templates/{key}/copy`. |
| Exams | `/assessments` create, `/assessments/sessions` start, current question, submit answer, `/assessments/results` history/details. |
| Planner | `/tasks` date-scoped CRUD and completion, `/plans` generate/regenerate with explicit warnings and preservation of locked/manual commitments. |
| Analytics | `/dashboard` and `/analytics` compute persisted results, evidence, time, review counts and task progress. No mastery score is assigned to an unassessed account. |
| Documents | `/documents` multipart upload, paginated listing, metadata, content download, extracted sections, retry and deletion. Only original PDF/TXT content is used. |
| Recall and focus | `/decks` and nested cards CRUD, due cards and idempotent reviews; `/flashcard-reviews` history; `/focus-sessions` start/state/history/stats; `/goals` read/create/update. |
| Notifications | `/notifications`, `/notifications/{id}/read`, `/notifications/read-all`. Reads materialize upcoming reminders with deduplication; completed extraction and assessment recommendations can create persistent notifications. |
| Teacher | `/teacher/classrooms` creation, invitation, assignment and progress; `/classrooms` acceptance/leave, assignments, completion and assessment start. Teacher access requires the role and room ownership. |
| Tutor preparation | `/tutor/conversations` list/create and private message reads. `/tutor/turns` verifies context ownership and returns 503 without a provider. No unsuccessful prompt or fabricated reply is saved. |

## Adaptive learning and planning

- **Assessment score:** `round(100 × correct / count)` (half away from zero), calculated by the server. The API does not send the answer key before submission. Two consecutive correct/incorrect answers adjust target difficulty one level above/below the starting tier. Selection prefers ready prerequisites, under-sampled concepts, nearest difficulty, then lower measured mastery and stable ID order. A blocked concept can be used when no unblocked items remain; an insufficient bank returns fewer questions or a clear conflict if empty.
- **Mastery:** within one completed attempt, a correct answer earns the difficulty weight (`0.80`, `1.00`, `1.25` for intro, standard, challenge). The observed percentage is weighted correct evidence divided by all evidence. First evidence initializes mastery; later observations are blended with previous mastery at 60% new evidence for diagnostics and 45% for practice. The score is rounded to two decimals and evidence count increases by actual answered items.
- **Interpretation:** missing evidence means **Not assessed**, never weak. Measured states are **Needs practice** below 50, **Developing** 50–69.99, **Proficient** 70–84.99, and **Mastered** from 85. Evidence labels are limited (<3 answers), moderate (3–7), or strong (8+); they are heuristic counts, not statistical confidence. A prerequisite is ready at 70 with evidence. Learning paths order prerequisites before targets.
- **Atomic completion:** answer, server result, updated mastery, mastery history and learning activity are saved in one PostgreSQL transaction. A unique submission ID replays the same response; duplicate or out-of-sequence responses do not duplicate history. Planner and dashboard queries project that committed data directly.
- **Planner:** prefers nearer concept deadlines and weaker measured concepts, orders prerequisite practice, reserves commitments, and fits up to three 15–25 minute study blocks per day with five-minute breaks between generated blocks. Rescheduling detects time overlaps. Dates are interpreted in the learner’s time zone; elapsed activity is stored as UTC. Empty or overbooked availability returns warnings rather than stretching workloads.
- **Flashcards:** Again is due in 10 minutes and resets repetition count. Hard extends interval by ~1.2× and lowers ease; Good uses stored ease; Easy increases interval/ease. Intervals cap at 365 days. The algorithm is deterministic and not presented as scientifically validated.

## Security and frontend integration

ASP.NET Core Identity hashes passwords and enforces account lockout. Access tokens are eight-minute JWTs; refresh sessions expire after 30 days, rotate on use, store only SHA-256 hashes, and revoke their family on reuse. Logout, password changes and account deletion revoke access. Origins are explicitly allowed; unsafe cookie operations require a custom header. Student registration cannot grant Teacher or Administrator. Operator-only role grants invalidate pre-grant JWTs. EF queries scope owner IDs and use parameterized queries, unique constraints, bounded reads and PostgreSQL transaction locks for shared learner updates.

Demo mode retains all original interactions and visuals. Real mode connects sign-in, profile/preferences, subjects and concept/question authoring, adaptive assessment, knowledge graph, planning, dashboard/analytics, documents, flashcard creation/edit/review, focus sessions and in-app notifications. No real API failure silently substitutes mock records. The browser holds access credentials in memory. Teacher classroom workflows are API-only in real mode. Tutor real mode explicitly shows inference is unavailable.

The classroom API requires learner acceptance before showing room assignments or results. An assigned assessment copies only shared educational content into an immutable learner subject. Teachers see accepted classroom roster members and linked classroom results, not private student documents, conversations, energy check-ins or unrelated assessment history.

## Local startup and deployment

See [SETUP.md](docs/SETUP.md) for local PostgreSQL, both frontend modes, a safe optional fictional seed, EF commands, the API reference, tests, and Vercel/Railway configuration. No production deployment was made. Credentials and records created for local verification are outside Git.

## Verification

| Check | Result |
| --- | --- |
| .NET 10 / PostgreSQL | Used .NET SDK 10.0.405 and native PostgreSQL 18.6. Both EF migrations applied to isolated development and test databases. No in-memory substitute was used. |
| Backend build and xUnit | Release build and tests passed: 8 domain tests and 8 PostgreSQL integration tests, 0 skipped. |
| PostgreSQL workflow | API tests covered concurrent duplicate answer retries and school assignment isolation, real TXT/PDF text extraction, and persisted mastery and study activity after restarting the test host. |
| Frontend quality | Strict TypeScript, ESLint and Vite production build passed. Build retains the pre-existing non-blocking Zod annotation warnings. |
| Frontend automated tests | 7 unit and 12 demo Chromium tests passed, including Galaxy/responsive/reduced-motion checks; 1 additional real API Chromium test passed from registration through dashboard and analytics after reload. |
| Dependency audit | npm and NuGet (including transitive packages) reported no known vulnerabilities at verification time. |
| Publication | Commit history and staged publication paths were checked for credential signatures and private artifacts. Use `git rev-parse HEAD` in the checkout or the linked GitHub `main` history for the published commit hash. |

## Limitations and Phase 3

- Real LLM, OCR, embeddings, pgvector, and generated quizzes/flashcards are deferred. Provider-independent contracts define structured responses, source ownership, cancellation and configuration; no Gemini/OpenAI/Adaption SDK, inference provider, or sponsor-credit assumption was installed.
- SMTP is optional; relay delivery was not verified in this environment. Identity recovery is unavailable until a relay is configured, and self-service email verification is deferred. Production shared key-ring encryption, storage lifecycle audits, quotas and operational monitoring need hosting-specific configuration.
- Teacher management and taking classroom assignments are API-only in real mode. Some profile/planner/recall settings available via API have no dedicated frontend controls. Demo-mode frontend translations still include some English-only copy.
- Local PDF processing supports text layers with size/page/text limits; scanned/encrypted/unsupported documents receive an explicit failure. The in-process parser uses a single worker and cooperative cancellation, not a hard CPU/memory sandbox. Private-file cleanup and backups must be managed by operators.
- Planner availability is weekly local clock time. It does not sync with external calendars or model time-of-day deadlines separately from the calendar day. Timeout/resume UI for in-progress student assessments is limited; completed records persist.
- Next: verify provider capabilities and opt-in consent; isolate document processing; add an owner-scoped vector store and validated citations; implement metered provider adapters and rate budgets; evaluate grounded tutor responses against a curated corpus before exposing generation to students. Keep uploaded content untrusted.
