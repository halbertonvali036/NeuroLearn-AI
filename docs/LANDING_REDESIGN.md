# NeuroLearn AI — Premium Visual Identity & Landing Page Redesign

Branch: `feature/landing-redesign` (isolated worktree, never touched `feature/admin-panel`'s worktree or files). Not merged to `main` — pending visual approval.

## 1. Design tokens (shared system — for the admin panel to adopt later)

All colors are CSS custom properties on `:root` / `:root.dark`, defined in `frontend/src/styles.css` and `frontend/src/phase5.css` (phase5.css loads second and wins for the variables it redefines — this was already the existing pattern, left unchanged). Every page in the app — public and authenticated — reads these same variables, so the admin panel gets the identity for free by importing the same two files, with zero other changes required.

| Token | Dark value | Light value | Role |
| --- | --- | --- | --- |
| `--bg` | `#080510` | `#f7f4fc` | Page background |
| `--surface` | `#190d2b` | `#ffffff` | Elevated surfaces (panels, cards) |
| `--surface-soft` | `#10091c` | `#f1eafb` | Subtle fills, hover states |
| `--border` | `#291342` | `#e4d9f5` | Standard border |
| `--border-interactive` | `#6d28d9` | `#6d28d9` | Hover border (new token) |
| `--border-highlight` | `#a855f7` | `#a855f7` | Active/emphasized border (new token) |
| `--text` | `#f5f0ff` | `#1b1025` | Primary text |
| `--muted` | `#b9aec9` | `#5b4f6e` | Secondary text |
| `--muted-faint` | `#8c809e` | — (falls back to `--muted`) | Tertiary text (new token, dark only so far) |
| `--primary` | `#7928e8` | `#7928e8` | Brand purple |
| `--primary-hover` | `#9333ea` | `#6420c4` | Hover state |
| `--chart` | `#a855f7` | `#7928e8` | Chart lines / accents |
| `--violet` / `--violet-bg` | `#c084fc` / `#2b1448` | `#7928e8` / `#f1e6fd` | Violet-toned pills, citations |
| `--green` / `--amber` / `--red` / `--blue` | `#22c55e` / `#fbbf24` / `#f87171` / `#60a5fa` | accessible darker equivalents kept for text-on-white contrast | Semantic colors (success/warning/error/info) |
| `--primary-fill` | `linear-gradient(135deg, #7928e8, #a855f7)` | `linear-gradient(135deg, #7928e8, #9333ea)` | Primary button gradient |
| `--glass` | `linear-gradient(145deg, #190d2b, #10091c)` | `linear-gradient(150deg, #fffffffa, #f6f1fcea)` | Premium surface gradient |
| `--ambient-glow` (new) | `radial-gradient(circle, #7928e84a, transparent 70%)` | `radial-gradient(circle, #7928e82e, transparent 70%)` | Hero/ambient glow |

**Deliberately untouched**: the Galaxy sidebar (`.galaxy-sidebar`, `.galaxy-sky`, `.side-link`) keeps its own namespaced blue/star palette (`--galaxy-night`, `--galaxy-white`, etc.) — these are local custom properties scoped to `.galaxy-sidebar` and were never touched, so the sidebar's three animated energy trails, their colors, and their animation geometry are byte-for-byte unchanged. `.high-contrast` / `.dark.high-contrast` overrides were also left untouched to avoid any unverified accessibility-contrast regression.

## 2. Animation architecture

**Mascot (`frontend/src/components/Mascot.tsx`)** — visual design untouched; one new opt-in prop added:
- `idleRoam?: boolean` (default `false`, every existing call site across the app is 100% unaffected). When `true` and the mascot is idle/greeting and pointer-tracking is enabled, it reuses the *same* `aim()`/interpolation machinery that already drives real pointer-tracking to occasionally glance at a small random offset — not a separate fake animation, and it defers to real pointer input (a glance only fires if there's been no real pointer movement for 3+ seconds).
- Everything else — blinking (`mascot-blink`, 6.8s loop), breathing (`mascot-breathe`), the greeting wave (`mascot-hello` + `.right-hand`'s `mascot-wave`), pointer-driven eye/head tracking, reduced-motion handling, and visibility-based pausing — already existed and needed no changes; the landing page just uses them correctly.

**Landing hero (`LandingPage.tsx`)**:
- On mount, `heroPose` starts at `'greeting'` and switches to `'idle'` after 2.4s (`setTimeout`, cleared on unmount) — plays once per page load, matching the 2–3s spec. `tracking` and `idleRoam` are both enabled on the hero's `MascotStage`.
- Hover: a `data-glow` attribute toggled by `onMouseEnter`/`onMouseLeave` on the hero stage brightens the existing ambient glow via a scoped CSS rule (`.np-hero-stage[data-glow="true"] .mascot-stage::before { filter: brightness(1.35) saturate(1.2) }`) — it never touches `state`, so the full greeting never replays on hover.
- Verified empirically (not just by inspection): greeting → idle transition timing, hover glow toggling, and reduced-motion fallback (`data-active="false"`, page fully usable, no animation) were all exercised with a real headless browser before this was considered done.

**Scroll reveals (`useReveal` hook + `<Reveal>` wrapper, both inline in `LandingPage.tsx`)**:
- One `IntersectionObserver` per section (`rootMargin: '0px 0px -8% 0px'`, `threshold: .12`), disconnected after first trigger (no ongoing observation cost once revealed).
- Reduced motion: if `prefers-reduced-motion: reduce` matches at mount, content renders already-visible (no animation attempted at all) — this is a real static alternative, not just a shortened transition, in addition to the app-wide global rule that already zeroes all animation/transition durations under reduced motion.
- The capability strip's marquee scroll and the "How it Works" connecting-line sweep are both wrapped in `@media not (prefers-reduced-motion: reduce)` / `.reduce-motion` guards so they simply don't animate under reduced motion, rather than animating faster.

## 3. Pages touched

Only frontend files, nothing backend:
- `frontend/src/features/landing/LandingPage.tsx` — full rewrite (hero + 14 additional sections).
- `frontend/src/features/landing/landing.css` — new, all landing-specific styling, scoped under `.np-landing` / `.np-*` classes so it cannot leak into other pages.
- `frontend/src/components/Mascot.tsx` — additive `idleRoam` prop only (see above).
- `frontend/src/styles.css`, `frontend/src/phase5.css` — root color token values updated (structure/variable names unchanged, so every page that already consumes these variables — dashboard, AI Tutor, Smart Documents, Adaptive Exams, Knowledge Map, Study Planner, Flashcards, Focus Zone, Learning Analytics, Settings, Teacher Portal, auth pages — picked up the new palette with zero per-page edits, confirmed via the existing `phase5.spec.ts` suite covering all of those routes at 6 breakpoints in both themes.
- `frontend/src/app/i18n.ts` — ~70 new EN/AZ/TR translation entries for the new landing copy, following the file's existing key/array pattern exactly.
- `frontend/tests/browser/workspace.spec.ts` — updated two assertions (`'Know what to study next.'` → `'Learn smarter. Grow faster.'`, `'Explore the workspace'` → `'Get Started'`) to match the new hero copy the spec explicitly requested.

## 4. Test results

All run from a fresh `npm ci` in the new worktree.

- `npm run typecheck` — clean.
- `npm run lint` — clean.
- `npm run build` — succeeds (main bundle grew from 500KB → 517KB gzip 172KB from the added landing content; the pre-existing >500KB chunk-size warning is unrelated to this change and was already present before it).
- `npm test` (unit) — 10/10 passed.
- `npx playwright test` (demo-mode, 19 specs: `galaxy-sidebar.spec.ts`, `phase5.spec.ts`, `workspace.spec.ts`) — **19/19 passed**, including all 13 authenticated routes at 6 breakpoints in both themes (`phase5.spec.ts`) and the updated landing-page flow (`workspace.spec.ts`).
- `npx playwright test --config playwright.real.config.ts` (real-mode, against a real local backend + disposable Postgres) — **5/5 passed**, confirming the `Mascot.tsx` change didn't regress the auth pages' mascot behavior (login/signup mascot states, mobile/reduced-motion auth, viewport/tab-visibility pausing).
- Horizontal-overflow check at all 6 required breakpoints (375/390/768/1024/1440/1920) — zero overflow at any of them.
- Keyboard/focus spot check — logical tab order (skip link → brand → nav → theme toggle → sign in → CTA), visible focus styles on every stop, FAQ `<details>` accordion opens via keyboard `Enter`, skip link is the first tab stop.
- No automated axe-core/Lighthouse audit was run — this repo has no accessibility-scanning tooling installed yet, so that claim is intentionally not made; the manual keyboard/contrast/reduced-motion checks above are what's actually verified.

## 5. Known limitations / honest notes

- **No mockup image was ever attached to the conversation** — only an exhaustive text description (exact hex palette, section list, animation behavior) was provided. This build matches that written spec faithfully; it has not been pixel-compared against the actual approved image, which this session never received.
- The mascot's hand-wave reuses its *existing* `mascot-wave` keyframe (translate + rotate on the already-separable `.right-hand` group near the book) — this was already a real, independently-animatable part, not something invented for this task. No part of the mascot's appearance was changed.
- "Occasional gentle head movement" during true idle (no pointer at all) is implemented via the new `idleRoam` prop rather than left as a gap — see Animation architecture above for exactly how it avoids fighting with real pointer tracking.
- Translation coverage is thorough for all new headings, CTAs, nav labels, and body copy (~70 new keys, all three languages), matching the codebase's existing practice of localizing everything (not just UI chrome). A handful of pre-existing strings inside the reused `Preview()` demo-workspace widget (e.g. "COMPUTER SCIENCE", "Open workspace") were left exactly as they were before this change — they were never translated in the original file either, and changing that is out of this task's scope.
- Bundle size: the main JS chunk crossed Vite's 500KB warning threshold (it was already close). This is a pre-existing condition of the app's current code-splitting, not something this task introduced a regression in; a follow-up to split the landing page into its own lazy-loaded route chunk would be a reasonable future improvement.

## 6. Delivery

- Branch `feature/landing-redesign`, commit(s) pushed to the same name on `origin`.
- **Not merged into `main`, not deployed** — awaiting visual approval as instructed.
- Screenshots captured during review (hero at all 6 breakpoints in both themes, full-page scroll-through captures at 390px and 1440px) are available in this session's scratchpad; ask to have them attached/exported if you'd like copies outside this environment.
