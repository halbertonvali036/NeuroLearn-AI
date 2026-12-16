import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'

test('slow configuration does not expose disabled forms; an existing reset link still works', async ({ page }) => {
  let respond!: () => void
  const waiting = new Promise<void>((resolve) => { respond = resolve })
  await page.route('**/api/v1/auth/config', async (route) => {
    await waiting
    await route.fulfill({ json: { googleSignIn: false, emailRegistration: false, passwordRecovery: false } })
  })
  await page.goto('/auth/register')
  try {
    await expect(page.getByText('Checking sign-in options…')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Create account', exact: true })).toHaveCount(0)
    await expect(page.getByText(/starting up after being idle/)).toBeVisible({ timeout: 6000 })
  } finally {
    respond()
  }
  await expect(page.getByText('Email sign-up is currently unavailable.')).toBeVisible()
  await expect(page.getByLabel('Display name')).toBeDisabled()
  await expect(page.getByLabel('Email', { exact: true })).toBeDisabled()
  await expect(page.getByLabel('Password', { exact: true })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Create account', exact: true })).toBeDisabled()
  await expect(page.getByText('You can create an account with Google.')).toHaveCount(0)
  await page.getByRole('link', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeEnabled()
  await page.getByRole('link', { name: 'Forgot password?' }).click()
  await expect(page.getByText('Password reset email is currently unavailable.')).toBeVisible()
  await expect(page.getByLabel('Email', { exact: true })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Request reset' })).toBeDisabled()
  await page.goto('/auth/reset#email=student%40example.test&token=existing-link')
  await expect(page.getByLabel('Email', { exact: true })).toHaveValue('student@example.test')
  await expect(page.getByRole('button', { name: 'Set new password' })).toBeVisible()
})

test('configuration failure offers a retry without disabling password sign-in', async ({ page }) => {
  await page.route('**/api/v1/auth/config', (route) => route.fulfill({
    json: { googleSignIn: false, emailRegistration: true, passwordRecovery: true },
  }))
  // Most recently registered routes run first.
  await page.route('**/api/v1/auth/config', (route) => route.fulfill({ status: 503 }), { times: 1 })
  await page.goto('/auth/login')
  await expect(page.getByRole('alert')).toContainText('Sign-in options couldn’t be checked.')
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeEnabled()
  await page.getByRole('button', { name: 'Retry' }).click()
  await expect(page.getByRole('link', { name: 'Forgot password?' })).toBeVisible()
})

async function stubGoogleSdk(page: Page) {
  await page.route('**/api/v1/auth/config', (route) => route.fulfill({
    json: { googleSignIn: true, emailRegistration: false, passwordRecovery: false },
  }))
  await page.route('https://accounts.google.com/gsi/client', (route) => route.fulfill({
    contentType: 'text/javascript',
    body: `window.google = { accounts: { id: {
      initialize(options) { this.onSuccess = options.callback; },
      renderButton(host) {
        const button = document.createElement('button');
        button.textContent = 'Continue with Google';
        button.onclick = () => this.onSuccess({ credential: 'browser-contract-fixture' });
        host.append(button);
      }
    } } };`,
  }))
}

test('Google credential submission failure stays visible when email registration is disabled', async ({ page }) => {
  test.skip(!process.env.VITE_GOOGLE_CLIENT_ID, 'Set a public test client ID to exercise the intercepted Google SDK.')
  await stubGoogleSdk(page)
  await page.route('**/api/v1/auth/google', (route) => {
    expect(route.request().headers()['x-neurolearn-session']).toBe('1')
    expect(route.request().postDataJSON()).toEqual({ credential: 'browser-contract-fixture' })
    return route.fulfill({ status: 503, json: { detail: 'Google sign-in is temporarily unavailable.' } })
  })
  await page.goto('/auth/register')
  await page.getByRole('button', { name: 'Continue with Google' }).click()
  await expect(page.getByRole('alert')).toContainText('Google sign-in is temporarily unavailable.')
  await expect(page.getByText('Email sign-up is currently unavailable.')).toBeVisible()
})

for (const method of ['google', 'login']) {
  test(`${method} redirects SuperAdmin to the panel and revalidates without a refresh cookie`, async ({ page }) => {
    test.skip(!process.env.VITE_GOOGLE_CLIENT_ID, 'Requires the intercepted Google SDK fixture.')
    await stubGoogleSdk(page)
    const account = { userId: randomUUID(), displayName: 'Admin QA', roles: ['Student', 'SuperAdmin'] }
    await page.route(`**/api/v1/auth/${method}`, (route) => route.fulfill({ json: {
      account, accessToken: 'browser-session-fixture', expiresAt: new Date(Date.now() + 600_000).toISOString(),
    } }))
    await page.route('**/api/v1/auth/me', (route) => {
      expect(route.request().headers().authorization).toBe('Bearer browser-session-fixture')
      return route.fulfill({ json: account })
    })
    await page.route('**/api/v1/admin/context', (route) => route.fulfill({ json: { roles: account.roles, platformName: 'NeuroLearn AI' } }))
    await page.route('**/api/v1/admin/overview', (route) => route.fulfill({ json: {} }))
    await page.goto('/auth/login')
    if (method === 'google') await page.getByRole('button', { name: 'Continue with Google' }).click()
    else {
      await page.getByLabel('Email', { exact: true }).fill('qa@example.test')
      await page.getByLabel('Password', { exact: true }).fill(randomUUID())
      await page.getByRole('button', { name: 'Sign in', exact: true }).click()
    }
    await expect(page).toHaveURL(/\/admin$/)
    await expect(page.getByRole('heading', { name: 'Overview', exact: true })).toBeVisible()
  })
}

test('a successful Google response opens the signed-in workspace', async ({ page }) => {
  test.skip(!process.env.VITE_GOOGLE_CLIENT_ID, 'Set a public test client ID to exercise the intercepted Google SDK.')
  const api = process.env.VITE_API_BASE_URL ?? 'http://127.0.0.1:5080'
  // Use a real local student session to exercise workspace loading after the
  // stubbed Google response. No external OAuth account or credentials are needed.
  const registered = await page.request.post(`${api}/api/v1/auth/register`, {
    headers: { 'X-NeuroLearn-Session': '1' },
    data: { email: `${randomUUID()}@example.test`, name: 'Google QA', password: `Browser-${randomUUID()}` },
  })
  expect(registered.status()).toBe(201)
  const session = await registered.json()
  await stubGoogleSdk(page)
  await page.route('**/api/v1/auth/google', (route) => route.fulfill({ json: session }))
  await page.goto('/auth/register')
  await page.getByRole('button', { name: 'Continue with Google' }).click()
  await expect(page).toHaveURL(/\/app$/)
  await expect(page.getByRole('heading', { name: 'Welcome back, Google' })).toBeVisible()
})
