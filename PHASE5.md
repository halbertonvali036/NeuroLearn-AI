# NeuroLearn AI — Phase 5

Ryze Hacks 2026 · Team Inception

Review branch: `frontend/phase5-redesign`, based on `origin/main` at `9eb04e4`.

## Visual review

These Chromium captures use the local demonstration workspace, except for the authentication captures, which use the real frontend against a disposable loopback API.

| Authentication | Student workspace |
| --- | --- |
| [Login · dark](docs/phase5/login-dark.jpg) | [Dashboard · dark](docs/phase5/dashboard-dark.jpg) |
| [Sign-up · light](docs/phase5/signup-light.jpg) | [Dashboard · light](docs/phase5/dashboard-light.jpg) |
| [Login · mobile](docs/phase5/login-mobile-dark.jpg) | [Dashboard · mobile](docs/phase5/dashboard-mobile-dark.jpg) |

[AI Tutor](docs/phase5/tutor-dark.jpg) · [Smart Documents](docs/phase5/documents-dark.jpg) · [Knowledge Map](docs/phase5/map-dark.jpg) · [Study Planner](docs/phase5/planner-dark.jpg) · [Adaptive Exams](docs/phase5/exams-dark.jpg)

## Design and product

- The approved reference was the book-reading mini robot PNG in `C:\Users\teyfu\Desktop\sekil`. No separate Login or Dashboard reference images were present in that directory. The split layout and study dashboard follow the written brief. `Canlı robot paneli.html` informed the orbital lighting, star layers and eased motion.
- Dark surfaces use deep blue and violet lighting. Light surfaces use cool paper tones and independent, higher-contrast foreground colors. Gold is reserved for the mascot and contextual highlights. Inter is self-hosted. The shared system covers page headings, panels, forms, empty and error states, overlays, charts and keyboard focus. English, Azerbaijani and Turkish workspace translations are preserved; the new auth, dashboard and upload labels are translated.
- Login, sign-up, recovery and reset share a persistent scene. Public production theme, motion and language preferences are stored only as appearance settings in the browser; the signed-in workspace still uses its existing preference flow. The credentials and reset flow use the existing API and session handling. The demo retains its credential-free onboarding.
- The dashboard prioritizes today’s unfinished study work or the next available recommendation, followed by calendar navigation, logged activity, subject evidence, learning goals and deadlines. Production data comes from `/workspace`, `/dashboard`, `/analytics` and `/tasks`. Recommendation links use backend concept IDs and the learner’s ready documents. The streak is calculated from observed days with positive study minutes. If no minute target exists, the goal tile labels the percentage as completion of today’s planned tasks.
- Tutor has a local thinking/error pose, a multiline composer and formatted code. The math renderer loads only when a message contains TeX markup. Smart Documents adds a file drop target alongside native file selection. Subjects, assessments, map, schedule, flashcards, focus, analytics, accessibility, settings and the demo teacher portal retain their existing actions and share the updated design. The Galaxy canvas still draws the original three trails and white stars.

## Mascot implementation

`frontend/src/components/Mascot.tsx` is an original, hand-authored **layered 2.5D SVG**. The gradient-lit shell, ears, lenses, pupils and highlights, eyelids, mouth shapes, arms, hands, book and loose page are separate vector geometry. The head has its own transform; gaze moves inside fixed lens clip paths; eyelids, individual blinks, hand gestures, expressions, body breathing and page movement have separate animation targets. There is no raster image or 3D model at runtime.

The auth shell passes a pose (`attention`, `privacy`, `loading`, etc.). The mascot receives no input string or password visibility value. It uses pointer coordinates for idle tracking, a small simulated gaze scan for email focus, and closed eyes while the password field or reveal control is focused. A brief celebration plays on the dashboard after successful auth, without holding up navigation. The remaining reusable poses support reading, thinking, greeting, gentle error, sleeping and focused study.

Pointer interpolation schedules frames only while the gaze has distance left to travel. Intersection and visibility checks suppress work offscreen or in a hidden tab. Both the system preference and the app motion control leave a useful static pose. The vector scales without a canvas backing buffer or a separate asset request. The existing Galaxy canvas retains its own resolution cap and motion lifecycle.

### Asset rights

The mascot and decorative orbits are original project vector paths based on the approved character direction. Neither reference image nor the HTML’s embedded third-party artwork or branding ships with the frontend. Existing NeuroLearn branding is retained. Inter is OFL-1.1; KaTeX, `remark-math` and `rehype-katex` are MIT. Their notices are shipped under `frontend/public/licenses/`. The KaTeX override places both rendering dependencies on the patched version audited with this branch. Untrusted Tutor markup is rendered without raw HTML, remote images or trusted TeX commands.

## Verification

The browser suites cover the existing workspace flows, sidebar animation, widths 375 / 390 / 768 / 1024 / 1440 / 1920, dashboard calendar routing, dropped files, functional real-mode login and enrollment, and mascot gaze, privacy, password reveal, loading, error, success, continuity, reduced motion and visibility. Use `PHASE5_SCREENSHOTS` to regenerate the optional captures from the demo and real Playwright suites.

| Check | Result |
| --- | --- |
| TypeScript and production build | Passed; only existing Rollup warnings about Zod annotation placement |
| ESLint | Passed |
| Frontend unit tests | 10 passed |
| Playwright demo | 19 passed |
| Playwright real mode | 5 passed against the committed .NET API and an isolated PostgreSQL 17 database |
| `npm audit` | 0 vulnerabilities |

Real-mode browser tests exercised account creation, sign-out and sign-in, SQL-backed learning data, recovery when email delivery is unavailable, and reset form behavior. The Tutor markup test uses a browser-only message fixture to verify TeX, code and untrusted markup presentation; it does not exercise a paid model. The production build was also opened in Chromium to check login, sign-up, recovery and reset at all six widths.

### Local browser performance

Medians of five fresh Chromium contexts per route and width, served by local Vite Preview production builds, with reduced motion and no network throttling. Heading ready measures elapsed navigation time until the visible route heading. These are local measurements, not production field metrics.

| Route | Width | Heading ready | First contentful paint | Layout shift | Encoded JavaScript |
| --- | ---: | ---: | ---: | ---: | ---: |
| Login, real mode | 390 px | 189 ms | 196 ms | 0.0005 | 166.7 kB |
| Login, real mode | 1440 px | 197 ms | 224 ms | 0.0009 | 166.7 kB |
| Dashboard, demo | 390 px | 315 ms | 160 ms | 0.0000 | 292.4 kB |
| Dashboard, demo | 1440 px | 370 ms | 216 ms | 0.0001 | 292.4 kB |

The review identified a loading-placeholder margin collapse. Keeping that margin inside the application root reduced the measured auth layout shift from about 0.067 to below 0.001 on mobile. Both routes made zero requests for raster mascot assets or 3D models. A desktop login probe also observed zero JavaScript animation-frame callbacks scheduled during two 500 ms windows: before pointer movement and after the gaze had settled. The art still uses CSS for idle motion when enabled.

## Integration and limits

- Google authentication, email verification, and a selectable “remember me” session duration do not have an existing backend flow. Password reset uses the real endpoint; receiving a link requires a configured reset-email service.
- Live AI-provider responses require configured provider credentials. The real-mode Teacher Portal is still the existing unavailable state; classroom API operations and role assignment remain backend-managed.
- This branch was built from committed `main` in a separate worktree. The parallel OCR and Tutor citations work in the original checkout is excluded. Integrate once that work is committed, retaining its streaming citation handling when reconciling `frontend/src/features/tutor/RealTutorPage.tsx`.
- The branch is for visual approval. No merge or production deployment has been performed.
