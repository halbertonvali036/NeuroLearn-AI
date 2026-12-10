# NeuroLearn AI — Phase 1 report

- **Team:** Inception · Ryze Hacks 2026
- **Project:** `NeuroLearn-AI/`
- **Scope:** Standalone, frontend-only adaptive learning demo. Phase 1 initialized local Git without publishing or deploying.

## Implemented pages

| Page | Working interactions |
| --- | --- |
| `/` Landing | Interactive product preview with map, exam and planner views; learning cycle, feature links and calls to action |
| `/auth/login`, `/auth/register`, `/auth/forgot`, `/auth/onboarding` | Validated fictional profile, onboarding goal and labeled recovery simulation |
| `/app` Overview | Derived mastery, subject progress, study time and prior-week comparison, deadlines, daily tasks, weak concepts and recent activity |
| `/app/subjects` My Subjects | Create, edit and delete subjects and concepts; group concepts into topics and edit acyclic prerequisites; open linked documents or assessments |
| `/app/documents` Smart Documents | File validation, local text/PDF preview, simulated processing, fixture summaries and concept links, scoped demo quiz, tutor and generated flashcards |
| `/app/tutor` AI Tutor | Conversation history, new chat, subject, document and concept context, four teaching modes, citations, feedback, follow-ups and loading/retry/unavailable UI |
| `/app/exams` Adaptive Exams | Diagnostic and practice sessions, starting difficulty, deterministic item selection, question navigation, answer explanations, score and mastery results |
| `/app/map` Knowledge Map | React Flow graph, zoom, pan, prerequisite edges, mastery states, focused practice/tutor links, ordered learning path and keyboard-accessible list |
| `/app/planner` Study Planner | Daily/weekly views, deadlines, priority, completion and rescheduling, weak-concept recommendations and bounded automatic practice blocks with breaks |
| `/app/flashcards` Flashcards | Deck and card creation, card editing, animated reviews, Again/Hard/Good/Easy ratings and deterministic due dates |
| `/app/focus` Focus Zone | Pomodoro configuration, pause/resume/reset, timed breaks, optional energy check-in, completed-session history and statistics |
| `/app/analytics` Learning Analytics | Stored mastery snapshots, assessment and activity history, subject performance, weaknesses and weekly study-time comparison |
| `/app/accessibility` Accessibility | Font scaling, high contrast, reduced motion, reading spacing, simplified sample reader and browser speech availability handling |
| `/app/teacher` Teacher Portal | Fictional class progress and weaknesses, session-only assessment and lesson material drafts |
| `/app/settings` Settings | Demo profile and study goal, language, appearance, accessibility, deadline notifications and confirmed local reset |

The shell adds a collapsible sidebar, mobile drawer, breadcrumbs, profile menu, local notifications and searchable routes/records via **Ctrl/Cmd+K**. i18next defaults to English; Azerbaijani and Turkish cover navigation, dashboard, accessibility controls and key adaptive workflow controls. Some interface copy and the fictional learning content are English.

## Architecture and adaptive flow

React, strict TypeScript and Vite power the SPA. Tailwind, CSS design tokens, shadcn-style primitives and Radix provide the visual system and interaction foundations. React Router handles routing; TanStack Query drives deferred mock requests and mutations. Zustand holds the shared student workspace. Recharts draws record-derived charts; React Flow renders prerequisite relationships; Framer Motion animates card reviews. React Hook Form and Zod validate demo auth forms.

- **Data:** the versioned `neurolearn.workspace` localStorage snapshot contains student records, preferences, completed assessments, tasks, study activity and tutor/flashcard progress. A storage failure keeps current changes in memory and reports the issue. Mock services and future API contracts are separate.
- **Assessments:** the next question targets one tier higher or lower after each answer, prefers an untested concept and falls back to the nearest available tier. Completion records a score from actual answers. Diagnostic evidence is weighted at 60% and practice at 40% when updating measured concepts. Reapplying the same completion ID is a no-op.
- **Downstream updates:** the same persisted change supplies the Knowledge Map, planner recommendations, dashboard and analytics. Concept IDs flow into the mock tutor and practice routes. Prerequisite-aware learning paths place unfinished prerequisites first.
- **Planning:** the planner fits up to three generated study blocks per day within a 15–120 minute daily budget, accounts for existing blocks, avoids duplicate scheduled concepts and inserts breaks between generated blocks. Completing a study task records activity; undoing completion removes the corresponding activity entry.
- **Failure and accessibility:** a route error boundary, inline retry and skeleton components, notifications, skip links, logical form labels, modal focus handling and explicit reduced-motion support are included.

## Future ASP.NET Core contracts

[`frontend/src/services/contracts.ts`](../frontend/src/services/contracts.ts) defines the original mock gateways and API proposals. This historical table preceded the actual Phase 2 API documented in [PHASE2.md](../PHASE2.md):

| Surface | Proposed routes and contract |
| --- | --- |
| Session | `GET /session`, `DELETE /session` → `SessionDto` or no active session. Server-managed session, no browser-stored secrets. |
| Workspace | `GET /workspace` → scoped workspace snapshot. `PUT /profile`, `PUT /preferences` → saved resource. |
| Curriculum | `PUT`/`DELETE /subjects/{id}` and `/concepts/{id}`; check subject ownership and prerequisite cycles server-side. |
| Documents | `POST /documents` as multipart, returning a processing `DocumentRecord`; `GET /documents/{id}` supplies state, summary and concept references. |
| Assessments | `POST /assessment-sessions` takes `StartAssessmentDto`. `POST /assessment-sessions/{id}/answers` takes `SubmitAnswerDto`, returns explanation plus next public question or result. Correct answers stay server-side until submission. |
| Planner | `PUT /tasks/{id}`, `PUT /tasks/{id}/completion`, `POST /plans` using `PlanRequestDto`. |
| Tutor | `POST /tutor/turns` using `TutorRequestDto`, `PUT /tutor/turns/{id}/feedback`; citations reference scoped materials. |
| Recall and study | `PUT /decks/{id}`, `PUT /decks/{id}/cards/{cardId}`, `POST /decks/{id}/cards/{cardId}/reviews`, `PUT /focus-sessions/{id}`. |

Use ISO-8601 timestamps and calendar date strings for daily schedules, JSON camel case, and ASP.NET Core Problem Details for failures. Map IDs to PostgreSQL UUIDs and use EF Core transactions for answer submission, finalized mastery and linked activity. Define question-bank versioning, ownership and idempotency semantics in OpenAPI before implementing HTTP adapters.

## Demo boundaries and known limitations

- The profile flow does not create secure accounts or send email. Tutors use preset English responses; documents generate summaries, concepts and quizzes from fixtures without extracting PDF/TXT content. File previews depend on the browser, and uploaded previews are available only in the current document view.
- The question bank is intentionally small. User-created subjects and concepts can be organized and tracked but have no authored questions. Interrupted assessments and active timers do not resume after navigation or reload.
- The planner uses date-level capacity rather than clock-time calendar integration. Completed focus sessions persist. Teacher drafts are session-only and never affect student records.
- Browser storage is local to one origin and is intended for one active tab. There is no account sync, server-side privacy boundary, classroom sharing or automated speech language matching beyond the English sample.
- English fixture content and remaining English-only interface text, production screen-reader/cross-browser review, live data integrations and teacher workflow expansion are deferred.

## Local startup

```sh
npm ci
npm run dev
```

Node 22.12+ recommended. Run the frontend commands in [SETUP.md](SETUP.md#verification-commands) from `frontend/`.

## Verification results

| Check | Result |
| --- | --- |
| Strict TypeScript | Passed |
| ESLint | Passed |
| Production build | Passed; Rollup reported two non-blocking annotation comments in Zod |
| Unit tests | 7 passed: score, mastery weights and thresholds, difficulty ordering, idempotent completion and metrics, planner, recall scheduling and prerequisite ordering |
| Playwright Chromium | 9 passed, including workspace navigation, deep links, demo auth, document-to-practice/flashcards, timer and reset |
| Adaptive workflow regression | Passed: Computer Science diagnostic → map → planner → contextual tutor → practice → persisted dashboard and analytics |
| Responsive and keyboard checks | Passed at 375px, 768px and 1440px; light/dark switching and persistence, mobile drawer, desktop sidebar, skip link, command palette and language changes |
| npm audit | 0 reported vulnerabilities at verification time |

## Recommended Phase 2 sequence

1. Scaffold ASP.NET Core, EF Core migrations and PostgreSQL. Establish session auth, classroom authorization, per-user data ownership, DTO validation and OpenAPI.
2. Implement server-authoritative assessment sessions, idempotent grading and atomic mastery/activity writes. Run the existing diagnostic-to-practice browser scenario against HTTP adapters.
3. Add private document uploads and asynchronous extraction jobs. Serve inspectable source references and evaluate any opt-in, grounded tutor integration separately.
4. Implement planner and recall endpoints, resumable attempts, teacher persistence and privacy controls. Complete translation, screen-reader and cross-browser reviews before a public pilot.
