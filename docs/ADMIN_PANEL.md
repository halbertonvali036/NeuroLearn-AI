# Administration panel

The administration panel is a separate real-mode interface mounted at `/admin` (also reachable at `/app/admin`). It shares
the existing ASP.NET Core API and PostgreSQL database with the student workspace but has its own layout, navigation,
translations, theme and API client. No student page, route, mascot or landing-page design was changed to add it.

There is no separate admin login page. Every account signs in through the normal NeuroLearn sign-in screen at
`/auth/login`; after authentication the API's role data decides where the account lands. `/admin` and `/app/admin`
render the standard “page not found” experience for anyone whose server account is not an `Administrator` or
`SuperAdmin`, so the route reveals nothing about the panel. Hiding the route is only a privacy measure — every
administrative API call is independently authorized by the API policies and service checks.

## What it does

| Page | Source of truth |
| --- | --- |
| Overview | Counts and averages from `AspNetUsers`, `Documents`, `Subjects`, `Concepts`, `Attempts`, `Mastery`, `Feedback`, `Announcements`, `RefreshTokens` and `AiRequests`. |
| Users | Server-side paginated account list with role/status filters, per-account activity, role changes, suspension, session revocation and deletion. |
| Roles & permissions | Seeded roles plus a static capability matrix that mirrors the backend policies and service-level checks. |
| Teachers | Teacher-role accounts with real classroom, roster and assignment counts. |
| AI management | Recorded request volume, failures, input/output tokens, model/provider/status breakdowns and provider readiness. |
| Documents & learning | Aggregate document pipeline, intelligence/embedding health and recent processing failures. |
| System health | Live process, PostgreSQL, migration, worker-backlog, private-storage and provider-readiness checks. |
| Audit log | The persistent `AdminAudit` table, append-only and independent of user accounts. |
| Announcements | Draft → publish → archive lifecycle. Publishing fans out ordinary notification rows. |
| Feedback | Student/staff submissions and triage status. Submissions survive account deletion. |
| Settings | Validated platform settings. Editing requires `SuperAdmin`. |

The panel never estimates provider cost. AI pages state explicitly that cost tracking is not configured and report only
the tokens recorded in `AiRequests`. Health checks never expose exception details, connection strings or secrets.

## Roles and authorization

Roles are seeded in the database and validated by ASP.NET Identity:

- `Student` — created by every public registration. Public registration ignores any `role` field sent by the client.
- `Teacher` — classroom owner. Cannot call administrative endpoints.
- `Administrator` — administrative operations on non-admin accounts, content, announcements, feedback and monitoring.
- `SuperAdmin` — everything an Administrator can do, plus managing administrator accounts, deleting accounts and
  changing platform settings.

Authorization is enforced twice:

1. Route policies in `Program.cs`: `admin` requires `Administrator` or `SuperAdmin`; `superAdmin` requires `SuperAdmin`.
2. Service checks in `AdminService`, so a misconfigured route still cannot escalate privileges. Admin-level target
   accounts can only be changed by a `SuperAdmin`, and the account performing an action cannot change its own status,
   delete itself or remove the last `SuperAdmin`.

Administrative endpoints live under `/api/v1/admin/*`. The student-facing additions are
`POST /api/v1/feedback` and `GET /api/v1/announcements`; both require an ordinary authenticated session.

## Unified sign-in and route privacy

- All accounts use the existing `/auth/login` page. The frontend never decides administrative access from an email
  address, a password comparison, `localStorage`, a query parameter or a client-side flag.
- The sign-in response contains roles built by `Sessions.Account` from the ASP.NET Identity role store. After login:
  `Administrator`/`SuperAdmin` → `/admin`; `Teacher` → `/app/teacher`; `Student` → `/app`.
- There is no `/admin/login` page. Entering `/admin`, `/app/admin` or any nested route while signed out, or while
  signed in without an administrative role, renders the ordinary animated 404 page. No access notice, no redirect to
  an admin-specific form, and no administrative navigation is shown.
- On entry the panel revalidates the session against `GET /api/v1/admin/context`. A revoked, expired or forged session
  becomes the same 404 page; the panel shell is never rendered from client state alone.
- The backend remains authoritative: anonymous calls to `/api/v1/admin/*` return `401`, student and teacher calls
  return `403`, and `superAdmin`-only operations re-check the role in `AdminService`.

## One-time SuperAdmin provisioning

There are no default credentials and no committed secrets. Bootstrap is an explicit operator command:

1. Apply migrations so the `SuperAdmin` role exists.
2. Register the person who will administer the platform through the normal registration flow. Registration always
   creates a `Student`, which is safe: the account cannot reach `/admin` yet.
3. Run the API once with the provisioning switch and the account email in configuration:

   ```powershell
   $env:Operations__SuperAdminEmail = 'operator@example.test'
   dotnet run --project backend/NeuroLearn.API -- --provision-superadmin
   ```

The command refuses to run if any `SuperAdmin` already exists, if the account is missing or suspended, or if the role
has not been seeded by migrations. It revokes the account's existing sessions by rotating the security stamp and writes
a `superadmin.provisioned` row to `AdminAudit` with actor `operator`. Further administrators are managed inside the
panel by an existing `SuperAdmin`; the operator command cannot be reused as a back door.

### Setting or rotating an administrator password

The designated account already has a password because it registered normally. If it needs to be set or rotated, use
the operator-only command below. The password is read from a hidden terminal prompt (or a one-shot environment secret
for automation), is never accepted as a command-line argument, is never echoed, and is stored only through Identity's
password hasher:

```powershell
$env:Operations__SuperAdminEmail = 'valibaylivali777@gmail.com'
dotnet run --project backend/NeuroLearn.API -- --set-admin-password
# New administrator password: ********
# Confirm administrator password: ********
```

Use a password manager to generate a unique 20+ character value; do not reuse a password from another service. The
command refuses non-administrator targets, suspended accounts and passwords shorter than 12 characters. It writes an
`admin.passwordReset` audit row (email only, never the password) and revokes every existing session. In non-interactive
automation, set `Operations__SuperAdminPassword` for that single process and unset it immediately afterwards.

## Platform settings

`PlatformSettings` is a small, validated key/value table. Only the keys declared in `PlatformSettingCatalog` are
accepted; unknown keys and invalid values are rejected.

| Key | Effect |
| --- | --- |
| `Platform.Name` | Display name in the admin shell. |
| `Platform.SupportEmail` | Escalation contact shown to administrators; may be empty. |
| `Registration.Enabled` | When `false`, `Sessions.Register` rejects every public sign-up with `403`. |

Settings edits are audited as `settings.updated` with the changed keys (never the values).

## Audit trail

`AdminAudit` records the action, target type/id, actor id/email, IP address, user agent, a JSON detail payload and a UTC
timestamp. It deliberately has no foreign key to users: deleting or suspending an actor does not erase history.
Actions currently recorded include role changes, suspension/activation, session revocation, account deletion,
announcement lifecycle, feedback triage, settings updates, SuperAdmin provisioning and operator password rotation.

The per-owner `Audit` table remains the student activity stream; the admin overview uses it only for a real
"active in the last 30 days" aggregate.

## Database migration

`20261212233403_AdminPanel` is additive:

- creates `Announcements`, `Feedback`, `PlatformSettings` and `AdminAudit`;
- inserts the `SuperAdmin` role;
- adds indexes used by the overview, audit and feedback queries.

It does not drop, rename or rewrite existing tables or rows. Apply it with the normal deployment migration step before
starting an API version that uses the panel. The one-time provisioning command intentionally does not run migrations
implicitly.

## Running locally

The admin portal requires real mode. Demo mode has no server roles, so `/admin` intentionally shows the same 404 page
as any other unknown address instead of fake data.

```powershell
# API (from backend/)
$env:ConnectionStrings__Main = 'Host=127.0.0.1;Port=55432;Database=neurolearn_dev;Username=neurolearn_dev;Password=<local password>'
$env:Jwt__SigningKey = '<at least 32 random bytes, base64>'
dotnet run --project NeuroLearn.API

# Frontend (from frontend/)
$env:VITE_API_MODE = 'real'
$env:VITE_API_BASE_URL = 'http://127.0.0.1:5080'
npm run dev -- --host 127.0.0.1
```

Open `http://127.0.0.1:5173/auth/login` and sign in with an administrative account; you are redirected to `/admin`.
The panel keeps its own appearance preferences (light/dark, English/Azerbaijani/Turkish) separately from the student
workspace, and remains usable from desktop to mobile widths.

## Visual design

The panel uses the same approved premium purple identity as the public site and the student workspace. There is no
separate admin palette: `frontend/src/features/admin/admin.css` is scoped under `.admin-shell` and consumes the shared
tokens from `styles.css` (light) and `phase5.css` (dark) — `--bg`, `--surface`, `--surface-soft`, `--border`,
`--border-interactive`, `--border-highlight`, `--text`, `--muted`, `--primary`, `--chart`, `--violet`, `--glass`,
`--primary-fill`, `--shell-background` and the semantic tones.

- Surfaces are glass panels over a fixed ambient purple glow; elevation is restrained to card hover and dialogs.
- Navigation animates in once when the portal opens, not on every route change; route content replays a short
  `admin-view-in` transition keyed on the pathname, so the sidebar never remounts or refetches.
- Data visualisation keeps Recharts entrance animation, disabled through `usePrefersReducedMotion` when the visitor asks
  for reduced motion (Recharts animates in JavaScript, so CSS alone cannot stop it).
- Every animation and transform is also disabled by the global `prefers-reduced-motion` and `.reduce-motion` rules.
- The animated robot 404 remains the only thing an unauthorized visitor sees at `/admin` and `/app/admin`.

## Verification

- Backend: `dotnet build NeuroLearn.sln -c Release`, `dotnet test NeuroLearn.sln -c Release` with
  `NEUROLEARN_TEST_POSTGRES` pointing at a disposable `_test` database.
- New integration coverage in `PostgresTests` asserts: students and anonymous callers are rejected; an `Administrator`
  cannot promote accounts, edit settings or delete users; a `SuperAdmin` can change non-admin roles (with an audit row);
  publishing an announcement reaches the existing notification endpoint; feedback triage is audited; and the
  registration setting is enforced and then restored.
- Frontend: `npm run typecheck`, `npm run lint`, `npm run build`, `npm test`.
- Playwright covers the animated 404 page at desktop and mobile widths, the articulated head-shake, reduced motion,
  and the fact that anonymous and student sessions see 404 at `/admin` and `/app/admin` while the API returns 401/403.
- `tests/real/admin-design.spec.ts` additionally verifies the premium shell, navigation and dialog transitions, both
  themes, the language switch, the AI chart, the mobile drawer and reduced motion against a real administrator session.
  It self-skips unless `ADMIN_TEST_EMAIL` and `ADMIN_TEST_PASSWORD` are set; it never falls back to a fake session.
- Screenshots captured from a real API session are stored in `docs/admin/screenshots/`.

## Screenshots

Captured from a live API session against PostgreSQL (`docs/admin/screenshots/`):

| File | Page |
| --- | --- |
| `overview.png` | Overview at desktop width |
| `overview-dark.png` | Overview in dark theme |
| `overview-mobile.png` | Overview at mobile width |
| `mobile-navigation.png` | Mobile navigation drawer |
| `users.png`, `user-detail.png` | User list and account management dialog |
| `roles.png` | Roles and capability matrix |
| `teachers.png` | Teacher roster with classroom counts |
| `ai-management.png` | AI usage, failures and provider readiness |
| `documents.png` | Document pipeline health |
| `system-health.png` | Live infrastructure checks |
| `audit-log.png` | Persistent admin audit trail |
| `announcements.png` | Announcement lifecycle |
| `feedback.png` | Feedback triage queue |
| `settings.png` | Platform settings |
| `notfound-desktop.jpg` | Animated 404 page at desktop width (head-shake pose) |
| `notfound-mobile.jpg` | Animated 404 page at mobile width |

## Deliberate limitations

- No provider cost, invoice or price table: the platform does not track billing data.
- No fabricated OCR, pgvector or infrastructure metrics. Health reports only checks the process can actually perform.
- AI-generated content keeps its existing review-before-commit rules; the admin panel does not auto-publish AI drafts.
