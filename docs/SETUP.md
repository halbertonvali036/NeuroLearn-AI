# Local development and deployment preparation

## Prerequisites

- Node.js 22.12+ and npm
- .NET 10 LTS SDK (`dotnet --list-sdks`)
- PostgreSQL (18.6 verified) and a dedicated development database
- Docker is optional. The repository includes a Compose database service and a backend Dockerfile.

## Local PostgreSQL

From the repository root, set `POSTGRES_PASSWORD` in your shell to a new, unique development password, then run `docker compose up -d postgres` when Docker is available. The service binds only to `127.0.0.1:55432`. Without Docker, use a local PostgreSQL installation and create an empty `neurolearn_dev` database. Do not run migrations or integration tests against databases containing real student data.

Use a DB owner or a dedicated migration role to apply the schema. In hosted environments, provision a separate runtime DB user with only the application data permissions it requires. Back up production data, inspect the migration SQL, and apply changes as a controlled release step; startup does not run migrations secretly.

## API environment and startup

PowerShell example (replace the connection string placeholder locally; no values need to go into Git):

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Main = 'Host=127.0.0.1;Port=55432;Database=neurolearn_dev;Username=neurolearn_dev;Password=<local password>'
$env:Jwt__SigningKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
$env:Auth__AllowInsecureLoopbackCookie = 'true'
$env:Cors__Origins__0 = 'http://127.0.0.1:5173'

cd backend
dotnet tool restore
dotnet ef database update --project NeuroLearn.Infrastructure --startup-project NeuroLearn.API
dotnet run --project NeuroLearn.API --urls http://127.0.0.1:5080
```

Use a modern PowerShell version for the random-byte example, or generate the Base64 value with `openssl rand -base64 48`. Keep the signing key stable across API process restarts if existing access JWTs should remain valid. Short-lived access JWTs and refresh cookies are separate credentials. The loopback cookie override applies only in `Development`; production requires Secure cookies.

| Configuration | Meaning |
| --- | --- |
| `ConnectionStrings__Main`, `Jwt__SigningKey` | Required. PostgreSQL connection and Base64 signing key with at least 32 random bytes. |
| `Jwt__Issuer`, `Jwt__Audience` | Optional; defaults to `NeuroLearn` and `NeuroLearn.Workspace`. |
| `Cors__Origins__0`, `Cors__Origins__1`, … | Exact frontend origins without trailing slashes. HTTPS in production. Development defaults permit `localhost:5173` and `127.0.0.1:5173` over HTTP. |
| `Auth__AllowInsecureLoopbackCookie` | Development-only opt-in for HTTP on loopback. Leave unset for HTTPS. |
| `Auth__CrossSiteCookies` | Defaults to `false` (`SameSite=Strict`). Enable only for a separate site over HTTPS; browsers may still block cross-site cookies. |
| *(none needed)* | Identity Data Protection keys and uploaded document bytes both persist in Postgres (`DataProtectionKeys`/`FileBlobs` tables via `IPrivateFiles`), not the local filesystem - no key-ring path or upload-root configuration is required, and both survive restarts/redeploys on hosts with no persistent disk. |
| `Hosting__TlsTerminatedAtProxy` | Set to `true` only when a trusted ingress enforces HTTPS. Keeps Kestrel from issuing HTTP-to-HTTPS redirects behind a TLS proxy. |
| `Auth__RequireEmailVerification`, `Auth__Codes__*` | Email verification gate for new password accounts (default `true` outside Development/Testing) and code lifetime/cooldown/attempt/send caps. See `docs/AUTHENTICATION.md`. |
| `Email__Provider`, `Email__Host`, `Email__Port`, `Email__Username`, `Email__Password`, `Email__ResendApiKey`, `Email__GmailClientId`, `Email__GmailClientSecret`, `Email__GmailRefreshToken`, `Email__BrevoApiKey`, `Email__FromAddress`, `Email__FromName`, `Email__AppBaseUrl` | Shared transactional email transport for verification codes and password-reset links: authenticated SMTP (`Provider=smtp`), Brevo's HTTPS API (`Provider=brevo`), the Gmail API with OAuth 2.0 (`Provider=gmail`), or Resend's HTTPS API (`Provider=resend`). HTTPS transports are required on Railway, which blocks outbound SMTP below the Pro plan. `AppBaseUrl` is the HTTPS frontend origin used to build the reset link. Without transport configuration, the API returns an explicit 503 for registration (when verification is required), resend and recovery requests. |
| `Google__ClientId` | Public Google Identity Services client ID. The API validates the browser's ID token against Google's signing keys; no client secret is stored. The frontend needs the same value as `VITE_GOOGLE_CLIENT_ID`. |
| `AI__Provider`, `AI__Model`, `AI__ApiKey`, `AI__TimeoutSeconds`, `AI__MaxRetries` | Reserved provider configuration with validated timeout/retry bounds. Setting these does not activate inference; Phase 3 must install and configure an actual provider adapter. |

The API exposes `/health/live`, `/health/ready`, and, in development, `/openapi/v1.json` and `/swagger`. Refresh-cookie operations (including registration and login) require `X-NeuroLearn-Session: 1` and reject disallowed browser origins. REST resources use the bearer access token. The frontend holds tokens in memory; a restricted HttpOnly cookie handles refresh and rotation.

Google Sign-In, email verification and the completed password-reset flow are documented end-to-end — Google console origins, Brevo/Gmail/Resend setup, security properties and rollout order — in `docs/AUTHENTICATION.md`. Development and Testing default `Auth__RequireEmailVerification` to `false`, so local sign-in stays instant.

For an operator-only teacher grant, set `Operations__TeacherEmail` to an existing account and run `dotnet run --project NeuroLearn.API -- --grant-teacher`. Public registration always creates a Student. No public Administrator assignment exists.

### Optional fictional records

In `Development`, after migrating a loopback database with a name ending in `_dev`, register a fictional `@example.test` account and set `Operations__SeedEmail` to its address. Run `dotnet run --project NeuroLearn.API -- --seed-development`. This adds the four original subject templates, a small flashcard deck, a scheduled task, a private text file, and explicitly labeled fictional study activity. It does not create credentials, seed classrooms, or update existing account data. You can copy curriculum templates through the normal authenticated UI independently of this utility.

## Frontend environment and startup

Use `frontend/.env.local` (ignored) or set variables in the terminal:

```dotenv
VITE_API_MODE=real
VITE_API_BASE_URL=http://127.0.0.1:5080
# Optional: renders the "Continue with Google" button; omit to hide it.
VITE_GOOGLE_CLIENT_ID=<same public client ID as Google__ClientId>
```

From `frontend/`, run `npm ci` and `npm run dev -- --host 127.0.0.1`. Open `http://127.0.0.1:5173`, not `localhost`, when the API cookie is on `127.0.0.1`. Set `VITE_API_MODE=demo` to use the original offline demo. `VITE_` variables are public; never put secrets in them. A missing or failing backend in real mode surfaces an error.

## Verification commands

```sh
cd backend
dotnet build NeuroLearn.sln -c Release
dotnet test NeuroLearn.sln -c Release
dotnet list NeuroLearn.sln package --vulnerable --include-transitive

cd ../frontend
npm run typecheck
npm run lint
npm run build
npm test
npx playwright install chromium
npm run test:browser
npm audit
```

Set `NEUROLEARN_TEST_POSTGRES` to the connection string of a **disposable database ending in `_test`** before running .NET tests. The integration suite applies migrations there and writes uniquely named fictional test records; it never drops or truncates a database. Without that variable, integration tests are explicitly skipped. For `npm run test:real`, start the API against a disposable development database and include `http://127.0.0.1:4174` in the CORS allowlist. The browser test registers a new fictional account and checks real persistence. The original browser suite runs independently in demo mode.

## Deployment preparation

- **Vercel:** use `frontend/` as the root, npm's build script and output directory `dist`. The checked-in Vercel configuration handles React Router deep links.
- **Railway:** use `backend/` as the root and the included Dockerfile. Set the provider secret variables and `Hosting__TlsTerminatedAtProxy` as appropriate, apply EF migrations before bringing up a new revision, and mount persistent private storage. Health check path: `/health/ready`.
- **Cookies:** prefer same-site custom domains or a controlled same-origin proxy for the API. Unrelated `vercel.app` and `railway.app` domains are cross-site; the `None` configuration cannot override browsers that block third-party cookies.
- Compose and hosting configuration are templates. No cloud resource was provisioned and the app was not deployed as part of this work. Docker was unavailable in the verification environment.
