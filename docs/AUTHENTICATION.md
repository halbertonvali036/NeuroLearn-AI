# Authentication

The authentication upgrade adds four things to the original password-only flows: real Google Sign-In, a six-digit
email verification step for new password accounts, a completed self-service password reset, and one free transactional
email transport (SMTP, Brevo, Gmail API or Resend) that both flows share. This document is the operator's runbook: what to configure,
where to click, and what the security properties are.

## Flow overview

| Flow | Endpoint | Behaviour |
| --- | --- | --- |
| Register (password) | `POST /api/v1/auth/register` | Creates a Student account. When verification is required the response is **202** with `{ verificationRequired: true, email, resendCooldownSeconds }` and a six-digit code is emailed; no session or cookie is issued yet. |
| Verify email | `POST /api/v1/auth/verify-email` | `{ email, code, password }` → checks both the registration password and the code, confirms the mailbox, and issues the normal session. |
| Resend code | `POST /api/v1/auth/resend-verification` | `{ email }` → always the same generic acknowledgement. A real message is sent only for an existing, unconfirmed, non-disabled account, and only outside the cooldown/ hourly cap. |
| Login (password) | `POST /api/v1/auth/login` | If the account exists and the password is correct but the mailbox is unconfirmed, returns **403** with `code: "email_verification_required"` (no session). The frontend switches to the code step. |
| Google Sign-In | `POST /api/v1/auth/google` | `{ credential }` where `credential` is the Google Identity Services ID token. Validated server-side; creates or links an account and returns a normal session. |
| Forgot password | `POST /api/v1/auth/forgot-password` | Generic acknowledgement before checking the account or contacting the provider. Emails a single-use reset link for eligible password accounts, including password accounts linked to Google. Google-only accounts continue to use Google Sign-In. Requires a configured transport and `Email__AppBaseUrl`. |
| Reset password | `POST /api/v1/auth/reset-password` | `{ email, password, token }` → sets the new password, marks the mailbox confirmed (delivery proved ownership), consumes any outstanding verification code and **revokes every refresh-token family** for the account. |

Login, refresh, logout and change-password are unchanged in shape; the only addition is the 403 gate above.

### Machine-readable error codes

`ProblemDetails` responses carry an optional `code` extension so the SPA can branch without matching English titles.
`HttpProblem.code` / `ApiProblem.code` in the frontend surface it.

| `code` | Status | Meaning |
| --- | --- | --- |
| `email_verification_required` | 403 | Correct password, mailbox not yet confirmed. Show the verification step. |
| `invalid_verification_code` | 400 | Code wrong, expired or out of attempts. Same message in every failure case. |
| `google_sign_in_failed` | 401 | The Google credential failed signature/issuer/audience/lifetime validation. |
| `google_email_unverified` | 400 | Google did not assert `email_verified` for this identity. |
| `google_email_not_authoritative` | 400 | Google does not manage the mailbox; use email and password. |
| `account_email_unverified` | 409 | A local account exists with this email but has not confirmed its mailbox; Google linking is refused until it does (prevents pre-registration hijacking). |

## Backend configuration (`backend/`)

All settings are environment variables (`__` separates configuration sections). No credential belongs in Git,
`appsettings*.json`, a query string, or a log line.

| Variable | Default | Meaning |
| --- | --- | --- |
| `Auth__RequireEmailVerification` | `true` outside Development/Testing | When `true`, password registrations must confirm their mailbox before login. Leave unset in local dev for instant login. Set to `false` temporarily in production only as a staged rollout switch. |
| `Auth__Codes__LifetimeMinutes` | `10` | Code lifetime (clamped 1–60). |
| `Auth__Codes__ResendCooldownSeconds` | `60` | Minimum gap between sends to one account, tracked separately for verification and password reset. |
| `Auth__Codes__MaxAttempts` | `5` | Wrong guesses before the code is dead and a resend is required. |
| `Auth__Codes__MaxSendsPerHour` | `5` | Per-account hourly cap, tracked separately for verification and password reset. |
| `Auth__TrustProxyClientIpHeader` | unset (disabled) | Set to the exact header name a trusted reverse proxy/load balancer overwrites on every hop - `X-Real-IP` on Railway, `X-Forwarded-For` on Render - only when untrusted auth traffic enters exclusively through that edge. Comma-separated values (hop chains) use the first address. Leave unset for direct TCP or untrusted private services, which can supply arbitrary headers. |
| *(none needed)* | — | ASP.NET Data Protection keys persist in the `DataProtectionKeys` table via `PersistKeysToDbContext<LearningDb>()` - no key-ring path or mounted volume required. Every replica shares the same database, so this also satisfies "every replica that redeems tokens must share the same key ring" automatically. |
| `Email__Provider` | `smtp` | `smtp`, `resend`, `gmail` or `brevo`. |
| `Email__Host`, `Email__Port` | —, `587` | SMTP relay host and STARTTLS port. |
| `Email__Username`, `Email__Password` | — | SMTP credentials. |
| `Email__ResendApiKey` | — | Resend API key when `Email__Provider=resend`. |
| `Email__GmailClientId`, `Email__GmailClientSecret` | — | OAuth **Web application** client from a Google Cloud project used only for the sending account. Never the Google Sign-In client. |
| `Email__GmailRefreshToken` | — | Offline refresh token for the dedicated sender (`gmail.send` only). Sealed on Railway; never logged. |
| `Email__BrevoApiKey` | — | Brevo transactional API key when `Email__Provider=brevo`; sent in the `api-key` header. |
| `Email__FromAddress`, `Email__FromName` | —, `NeuroLearn AI` | Envelope sender. Must be a verified sender/domain at the provider. |
| `Email__AppBaseUrl` | — | Public **HTTPS** frontend origin with no path or query, e.g. `https://neurolearn-ai-nine.vercel.app`. The reset link is built as `<origin>/auth/reset#...`. Required for password reset only. |
| `Email__TimeoutSeconds` | `15` | Per-message delivery timeout (clamped 5–60). |
| `Google__ClientId` | — | The OAuth **Web application** client ID. No client secret is used by this flow. |
| `Google__ClockSkewSeconds` | `60` | Token clock skew (clamped 0–300). |

If the transport is unconfigured, every entry point that would send mail fails explicitly with **503** — registration
(when verification is required), resend, and forgot-password. After configuration, delivery failures are logged without
message contents and do not change the address-based acknowledgement. The admin health panel reports whether a
transport is configured. Check your provider's delivery logs to confirm it works.

`Jwt__SigningKey` doubles as the root for the code hashing key: the API derives a separate HMAC key via domain
separation, so rotating the JWT key invalidates outstanding codes (they are short-lived and re-issuable), while a code
table read never reveals a usable code.

### Applying the migration

The migration `20261213200402_Authentication` creates `EmailCodes` and first runs:

```sql
UPDATE "AspNetUsers" SET "EmailConfirmed" = TRUE;
```

That grandfathering step is mandatory: every account that predates this feature must be treated as already confirmed,
otherwise the new login gate would lock out the entire existing user base. Apply the migration **before** the new API
revision starts serving traffic, following the project rule that startup never migrates silently:

From `backend/`, run `dotnet tool restore` and generate the SQL with
`dotnet ef migrations script 20261212233403_AdminPanel 20261213200402_Authentication --idempotent --project NeuroLearn.Infrastructure --startup-project NeuroLearn.API`.
Back up the database, inspect the script, and apply it from an authorized migration environment that can reach the
Railway database. The equivalent EF command is
`dotnet ef database update --project NeuroLearn.Infrastructure --startup-project NeuroLearn.API` with the release
database in `ConnectionStrings__Main`. A local `railway run` does not make Railway private network addresses reachable.

## Frontend configuration (`frontend/`)

| Variable | Meaning |
| --- | --- |
| `VITE_GOOGLE_CLIENT_ID` | The same public client ID as `Google__ClientId`. Build-time value: changing it requires a redeploy on Vercel. When absent the Google button is hidden entirely. |
| `VITE_API_MODE=real`, `VITE_API_BASE_URL` | Unchanged; required for the real auth flows. |

`VITE_` variables are public by definition. **Never** put `Google__ClientSecret`, the SMTP password, the Brevo API key,
the Gmail client secret/refresh token or the Resend key in a `VITE_` variable.

## Google Cloud console setup

This project uses the **Google Identity Services ID-token** flow: the browser renders Google's official button, Google
returns a signed ID token, and the API verifies its RS256 signature against Google's published JWKS. There is no
redirect URI, no authorization-code exchange and no client secret to store.

1. Open <https://console.cloud.google.com/> and create (or select) a project, e.g. `neurolearn-ai`.
2. In **Google Auth Platform → Branding**, set the app name (`NeuroLearn AI`), support email and developer contact.
   In **Audience**, choose *External* and add your test Google accounts while the app is in *Testing*. Publish the app
   when you're ready for public sign-in. This flow uses only basic identity (`openid`, email, and profile).
3. In **Google Auth Platform → Clients → Create client**, choose **Web application**.
   - **Authorized JavaScript origins** (exact scheme + host + port, no path, no trailing slash):
     - `http://localhost` and `http://localhost:5173` for local development, per the
       [Google setup guide](https://developers.google.com/identity/gsi/web/guides/get-google-api-clientid).
       Run both the local frontend and API on `localhost` so refresh cookies work.
     - `https://neurolearn-ai-nine.vercel.app` for the current production alias
     - any future custom domain, added at the same time it is attached
   - **Authorized redirect URIs**: none required for this flow. Add them only if the app later switches to
     `ux_mode: 'redirect'`.
4. Copy the **Client ID** (ends in `.apps.googleusercontent.com`).
5. For local development, set `Google__ClientId` in the API shell and `VITE_GOOGLE_CLIENT_ID` in `frontend/.env.local`.
   Use `VITE_API_BASE_URL=http://localhost:5080`, `Cors__Origins__0=http://localhost:5173`, and
   `Auth__AllowInsecureLoopbackCookie=true`. Start the API on `http://localhost:5080` and Vite with
   `npm run dev -- --host localhost`. For Railway and Vercel, follow the rollout below after release approval.
   Both sides must use the same client ID because the API validates it against the token's audience.

Sign-in creates a **Student** account with `EmailConfirmed = true` (Google already verified the address) and otherwise
uses the same JWT + rotating refresh-cookie session as password login. Roles are never copied from Google; an existing
account keeps its Teacher/Admin/SuperAdmin roles, and the Google identity is attached as an external login rather than
replacing the password. Initial registration and automatic linking require a Gmail or Google Workspace address
that Google can currently vouch for. Users with other email addresses can register with a password and email code.

## Free email provider setup

**Railway blocks outbound SMTP on Free/Trial/Hobby**, so a Railway deployment needs an HTTPS transport:
`brevo` (recommended, simplest), `gmail` (Gmail API with OAuth 2.0), or `resend` (needs a DNS-controlled domain
to reach anyone other than the Resend account owner). SMTP remains available for local development or a host
that allows outbound SMTP. `Email__Provider` selects exactly one; the transport is never mixed or auto-fallen back,
and an unconfigured provider fails registration/resend/recovery with an explicit **503**.

### Brevo HTTPS API — 300 emails/day, no domain required

Verified *sender address* is enough to send to any recipient; no custom domain, no DNS records, no card.

1. Sign up at <https://www.brevo.com/> (free plan) and confirm your account email.
2. **Senders, Domains & Dedicated IPs → Senders → Add a sender**: add the address you will send from (a mailbox you
   control is fine, e.g. `neurolearn.mailer@gmail.com`) and click the confirmation link Brevo emails you.
3. **SMTP & API → API Keys → Generate a new API key**: choose the **transactional** API key type. The value starts
   with `xkeysib-`; store it only in Railway (Seal it), never in chat, Git or frontend variables.
4. Set on the API service:
   ```
   Email__Provider=brevo
   Email__BrevoApiKey=<sealed transactional API key>
   Email__FromAddress=<verified sender address>
   Email__FromName=NeuroLearn AI
   Email__AppBaseUrl=https://neurolearn-ai-nine.vercel.app
   ```
   Requests go to `https://api.brevo.com/v3/smtp/email` with the key in the `api-key` header (never a query
   string) and the header is redacted from the API's HTTP logs.
5. Free plan limits: 300 emails/day. Beyond that Brevo returns **429** and the API reports the failure as a
   delivery error; it never pretends delivery succeeded. Check **Transactional → Logs** in Brevo to confirm sends.

### Gmail API — HTTPS + OAuth 2.0, ~500 recipients/day, no domain required

The Gmail API sends as a dedicated Gmail account using a long-lived OAuth refresh token, and only the
`gmail.send` scope. It is separate from Google Sign-In: use a **different Google Cloud project** so the Gmail
scope never appears on the student sign-in consent screen, and never ask a user for their Gmail password.

Setup, once, in the [Google Cloud Console](https://console.cloud.google.com/):

1. Create (or pick) the dedicated sender mailbox, e.g. `neurolearn.mailer@gmail.com`. Enable 2-Step Verification;
   if Google ever challenges the account, complete the challenge manually.
2. Create a **new project** named `neurolearn-mailer` and switch to it.
3. **APIs & Services → Library → Gmail API → Enable**.
4. **APIs & Services → OAuth consent screen**: user type **External**, fill app name, user support email and
   developer contact. Under **Data access / Scopes**, add exactly `https://www.googleapis.com/auth/gmail.send`
   (a *sensitive* scope). While the app is in **Testing**, add the sender address under **Test users**.
5. **APIs & Services → Credentials → Create credentials → OAuth client ID → Web application**. Add
   `https://developers.google.com/oauthplayground` as an authorized redirect URI (used once, below). Copy the
   **client ID** and **client secret**.
6. Get the refresh token: open <https://developers.google.com/oauthplayground>, click the gear icon, tick
   **Use your own OAuth credentials**, paste the client ID/secret, put
   `https://www.googleapis.com/auth/gmail.send` in the **Input your own scopes** box, authorize with the sender
   account, then **Exchange authorization code for tokens** and copy the **refresh token**. Sign out of the
   playground afterwards.
7. **Publish the app** (OAuth consent screen → **Publish app**). This is required: while the app stays in
   Testing, Google expires refresh tokens after **7 days**, so verification mail would silently stop working
   weekly. Published-but-unverified apps show a warning during consent and have a 100-new-user cap, which is
   irrelevant for a single controlled sender account. Full verification (which needs a verified owned domain)
   is not required for this flow.
8. Set on the API service:
   ```
   Email__Provider=gmail
   Email__GmailClientId=<client id>.apps.googleusercontent.com
   Email__GmailClientSecret=<sealed client secret>
   Email__GmailRefreshToken=<sealed refresh token>
   Email__FromAddress=neurolearn.mailer@gmail.com
   Email__FromName=NeuroLearn AI
   Email__AppBaseUrl=https://neurolearn-ai-nine.vercel.app
   ```
   The API refreshes and caches the access token in memory (`https://oauth2.googleapis.com/token`), retries once
   on **401** after a forced refresh, and reports **403/429** quota or scope failures as delivery errors. If the
   sender password changes, 2-Step Verification is reset, or the token is revoked, Google returns
   `invalid_grant`; the API logs a single redacted warning and recovery email fails with an explicit error until
   you repeat step 6 and replace `Email__GmailRefreshToken`.

Known limits and caveats: the free Gmail quota is roughly **500 recipients/day** for a personal account and is
not a contractual guarantee; automated mail can be throttled or flagged, and Google may suspend the sender
account. The `From` address is always the Gmail mailbox itself. For cohort-scale or long-lived delivery,
`brevo` or a domain-verified provider is the safer choice.

### Brevo SMTP — for local development on hosts that allow outbound SMTP

Brevo's free plan is enough for verification codes and reset links at demo scale, needs no card, and works through the
existing SMTP transport.

1. Sign up at <https://www.brevo.com/> (free plan).
2. **Senders, Domains & Dedicated IPs → Senders → Add a sender**: verify the address you will send from (e.g.
   `no-reply@yourdomain.com`, or an address you own if you have no domain yet). Click the confirmation link.
   A verified *sender* is sufficient to send to any recipient; authenticating a *domain* (SPF/DKIM records) is strongly
   recommended for deliverability but not required to get started.
3. **SMTP & API → SMTP**: note the relay host `smtp-relay.brevo.com`, port `587`, your login (account email) and
   generate an **SMTP key** (this is `Email__Password`, not your account password).
4. Configure the API environment on a host that allows outbound SMTP:
   ```
   Email__Provider=smtp
   Email__Host=smtp-relay.brevo.com
   Email__Port=587
   Email__Username=<brevo account email>
   Email__Password=<SMTP key>
   Email__FromAddress=<verified sender address>
   Email__FromName=NeuroLearn AI
   Email__AppBaseUrl=https://neurolearn-ai-nine.vercel.app
   ```

### Gmail SMTP — free for development and small demos

Works without a domain, but Google applies personal-account sending limits (~500 recipients/day) and can flag
automated mail. Acceptable for a hackathon demo, not for a real student cohort.

1. Enable 2-Step Verification on the Google account.
2. Create an **App Password** (<https://myaccount.google.com/apppasswords>).
3. Set `Email__Host=smtp.gmail.com`, `Email__Port=587`, `Email__Username=<gmail address>`,
   `Email__Password=<16-character app password>`, `Email__FromAddress=<gmail address>`. Keep the app password out of
   chat, screenshots and Git; revoke it if it is ever exposed.

### Resend — HTTPS, 100/day and 3,000/month on the free plan, requires a verified domain

1. Sign up at <https://resend.com/> and stay on the [free plan](https://resend.com/docs/knowledge-base/account-quotas-and-limits).
2. Open [**Domains → Add Domain**](https://resend.com/domains). Choose a subdomain of a team-owned domain, such as
   `mail.example.com`, and select a region. At your DNS host, copy each sending record's type, name, value and MX
   priority exactly as shown by Resend (DKIM and SPF/return-path records). Leave inbound receiving disabled.
3. In Resend, click **Verify DNS Records** and wait for **Verified**. Under the domain's configuration, leave open
   and click tracking off so password-reset links aren't rewritten. You don't need a mailbox for the sender address.
4. Open [**API Keys → Create API Key**](https://resend.com/api-keys), name it `NeuroLearn AI Railway`, choose
   **Sending access**, and scope it to that verified domain. Paste the key directly into the Railway backend
   service, **Variables → New Variable**. Use **Seal** for `Email__ResendApiKey`. Never paste it in chat,
   put it in frontend variables, or commit it.
5. Stage these variables on the Railway API service. Replace the example sender with an address at the exact
   verified domain and use the actual public HTTPS frontend origin with no path, query, or fragment:
   ```
   Email__Provider=resend
   Email__ResendApiKey=<sealed sending-only key>
   Email__FromAddress=no-reply@mail.example.com
   Email__FromName=NeuroLearn AI
   Email__AppBaseUrl=https://neurolearn-ai-nine.vercel.app
   Auth__RequireEmailVerification=true
   ```
   Data Protection keys persist in Postgres automatically - no key-ring path or volume to configure. For a
   public-edge-only API, also set `Auth__TrustProxyClientIpHeader` to the exact header your host's edge
   overwrites (`X-Real-IP` on Railway, `X-Forwarded-For` on Render) - see docs/HOSTING_MIGRATION.md for the
   current Render deployment.
   The SMTP variables are not needed with Resend. Stage changes for the coordinated release.
6. After the approved staging deployment, register with an inbox you control that differs from the Resend
   account email. Check **Resend → Emails** for delivery and confirm the message arrived. Enter the code, request
   another if needed after the cooldown, and complete password reset from the received link. Confirm the old
   password and sessions no longer work and the new password does.

A [verified sending domain is required for arbitrary recipients](https://resend.com/docs/knowledge-base/403-error-resend-dev-domain).
Without one, `onboarding@resend.dev` can send ordinary test emails only to the email address associated with the
Resend account. Use this only for a staging inbox smoke test. The team's existing DNS-controlled subdomain works
on Free; a `vercel.app` or `railway.app` hostname does not give the team DNS control for sender verification.

Emails are purple-branded HTML with a plain-text alternative, localized to English, Azerbaijani or Turkish from the
registration language or recipient's saved language preference. The verification message contains the six-digit code
and its configured expiry; the reset message contains the one-time link. Neither includes the user's password.

## Security properties (what is enforced, and where)

- **Codes are stored hashed.** `AuthCodes` keeps an HMAC-SHA256 digest plus a random per-row salt; the plaintext code
  exists only in the outgoing email. A database dump cannot be replayed against the API.
- **Brute force and email sends are bounded.** Five wrong guesses (`Auth__Codes__MaxAttempts`) invalidate the
  verification code. Verification and recovery each have a database-backed per-account cooldown and hourly cap.
  Registration, resend, and forgot-password share a 10/minute/IP budget; verification, reset and Google exchange
  share a separate 10/minute/IP budget. Other auth endpoints have a 30/minute/IP budget. The HTTP budgets are per instance.
- **Generic public responses.** Verification-required registration, resend and forgot-password use the same
  acknowledgements whether or not the address exists. Invalid verification, including for already confirmed addresses,
  returns the same error. Forgot-password queues all valid addresses before lookup or delivery; registration and resend
  still wait for the transport when they send. Recovery uses a bounded in-memory queue. A full queue gives a generic
  temporary 503, and a restart can interrupt a queued request; users can request a new link after the cooldown.
- **Google linking cannot be used to pre-hijack an account.** A Google identity is linked to an existing local account
  only when Google is authoritative for the verified mailbox, the local account is confirmed, and no different Google
  subject is already linked. A pending local registration is refused; the verification step checks the original password
  as well as the code. First-time sign-ins serialize by Google subject and normalized email to avoid duplicate accounts.
- **Password reset revokes access and refresh sessions.** Every refresh-token family for the account is revoked inside
  the same owner lock, outstanding verification codes are consumed, and the reset token (ASP.NET Identity's
  data-protected token, 30-minute lifespan) is single-use via the changed security stamp. Reset delivery proves
  mailbox ownership, so the account is marked confirmed.
- **Fragments, not query strings.** The reset link puts `email` and `token` in the URL fragment, which browsers do not
  send to servers or proxies; the SPA reads and immediately strips it.
- **Disabled accounts** are denied at every step: verification, resend, Google sign-in (including the linked-login
  fast path), reset and refresh.

## Local development and testing

`ASPNETCORE_ENVIRONMENT=Development` (and `Testing`) default `Auth__RequireEmailVerification` to `false`, so local
sign-in stays instant and the demo/real Playwright suites keep working without a mail server. To exercise the full
flow locally, set `Auth__RequireEmailVerification=true` plus a real SMTP/Brevo/Gmail/Resend configuration, or rely on
the integration tests, which replace only `IEmailSender` and `IGoogleIdentityValidator` with scripted doubles. The
provider transports themselves are covered by `EmailProviderTests`, which script the OAuth/API endpoints and assert
token caching and refresh, `401` retry, UTF-8 MIME construction, Brevo's payload shape and redacted error reporting.

```sh
# backend: authentication lifecycle, Google linking, reset revocation, unconfigured 503s
NEUROLEARN_TEST_POSTGRES='Host=127.0.0.1;Port=55433;Database=neurolearn_test;Username=neurolearn' \
  dotnet test NeuroLearn.sln -c Release --filter "FullyQualifiedName~AuthenticationTests"

# backend: email transports (no Postgres, no network: the provider endpoints are scripted)
dotnet test NeuroLearn.sln -c Release --filter "FullyQualifiedName~EmailProviderTests"

# frontend
npm run typecheck && npm run lint && npm run build && npm test
```

The tests read the verification code back from the captured message (never from the database, whose contents are
hashed), assert that five wrong attempts invalidate the code, that cooldown suppresses but does not expose a resend,
that Google creates exactly one account per subject and refuses to link unconfirmed mailboxes, and that reset
invalidates both old passwords and all prior refresh cookies.

## Production rollout order

First verify Google sign-in and live mail delivery locally or in staging, with `Auth__RequireEmailVerification=true`
and an HTTPS frontend origin for reset links. Leaving the verification variable unset enables it in Production.

1. In **Railway → neurolearn-api → Variables**, stage `Google__ClientId` and the `Email__*` variables for exactly one
   provider (`brevo`, `gmail` or `resend`). Keep
   `Cors__Origins__0=https://neurolearn-ai-nine.vercel.app`, `Hosting__TlsTerminatedAtProxy=true` and
   `Auth__CrossSiteCookies=true` for the current cross-site deployment. Data Protection keys persist in Postgres
   automatically, shared by every API instance that redeems password-reset tokens. Do not apply staged changes before release approval.
2. Temporarily turn off public registration in the admin settings. Apply the migration (grandfathering + `EmailCodes`).
   This prevents the previous API revision from creating an unconfirmed account after the grandfathering step, and
   keeps the previous frontend from receiving a registration response it cannot handle.
3. Deploy the new API revision.
4. In **Vercel → neurolearn-ai → Settings → Environment Variables**, set `VITE_GOOGLE_CLIENT_ID` for Production and
   keep `VITE_API_MODE=real` and `VITE_API_BASE_URL=https://neurolearn-api-production.up.railway.app`. Issue a new
   frontend build after deployment approval. Automatic Vercel deployment is disabled for `feature/email-production`.
5. Re-enable registration. Repeat registration, verification, Google sign-in and password reset with a test mailbox you control.

Wait for the owner's approval before merging or deploying. Do not paste credentials into chat or commit them.
