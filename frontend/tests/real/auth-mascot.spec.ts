import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'
import { capturePhase5 } from '../phase5Artifacts'

test('real auth keeps a single articulated mascot across forms and reacts to the login outcome', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.goto('/auth/login')
  const mascot = page.locator('.auth-stage .mascot')
  const position = () => mascot.locator('[data-layer="gaze"]').first().evaluate((node) => getComputedStyle(node).transform)
  await expect(mascot).toHaveAttribute('data-active', 'true')
  await capturePhase5(page, 'login-dark')
  const initial = await position()
  await page.mouse.move(1199, 254)
  await expect.poll(position).not.toBe(initial)

  const email = page.getByLabel('Email', { exact: true })
  const password = page.getByLabel('Password', { exact: true })
  await email.focus()
  await expect(mascot).toHaveAttribute('data-state', 'attention')
  await email.fill(`${randomUUID()}@example.test`)
  await password.focus()
  await expect(mascot).toHaveAttribute('data-state', 'privacy')
  await expect(mascot.locator('[data-layer="eyelid"]').first()).toHaveCSS('opacity', '1')
  await expect(mascot.locator('[data-layer="left-eye"]')).toHaveCSS('opacity', '0')
  await password.fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Show password' }).click()
  await expect(password).toHaveAttribute('type', 'text')
  await page.mouse.move(10, 100)
  await expect(mascot).toHaveAttribute('data-state', 'privacy')
  await page.getByRole('button', { name: 'Hide password' }).click()
  await expect(password).toHaveAttribute('type', 'password')

  let release: () => void = () => undefined
  const waitForTest = new Promise<void>((resolve) => { release = resolve })
  await page.route('**/api/v1/auth/login', async (route) => {
    await waitForTest
    await route.continue()
  }, { times: 1 })
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  try {
    await expect(mascot).toHaveAttribute('data-state', 'loading')
    await expect(page.getByRole('button', { name: 'Working…' })).toBeDisabled()
  } finally { release() }
  await expect(page.getByRole('alert')).toBeVisible()
  await expect(mascot).toHaveAttribute('data-state', 'error')

  const original = await mascot.elementHandle()
  await page.getByRole('link', { name: 'Create an account' }).click()
  await expect(page.getByRole('heading', { name: 'Create your account' })).toBeVisible()
  expect(await mascot.evaluate((node, first) => node === first, original)).toBe(true)
  await page.getByRole('button', { name: 'Toggle theme' }).click()
  await expect(page.locator('html')).not.toHaveClass(/dark/)
  await capturePhase5(page, 'signup-light')
  await page.getByLabel('Display name').fill('Visual Student')
  await email.fill(`${randomUUID()}@example.test`)
  await password.fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Create account', exact: true }).click()
  await expect(page).toHaveURL(/\/app$/)
  await expect(page.locator('.dashboard-mascot .mascot')).toHaveAttribute('data-state', 'celebrating')
  await expect(page.getByRole('heading', { name: 'Welcome back, Visual' })).toBeVisible()
  await expect(page.getByText('No subjects added yet')).toBeVisible()
})

test('Tutor renders formulae and code without trusting raw provider markup', async ({ page }) => {
  const conversationId = randomUUID()
  const now = new Date().toISOString()
  // Fixtures are scoped to the provider-output presentation; session and workspace requests go to the real API.
  await page.route('**/api/v1/tutor/conversations', (route) => route.fulfill({ json: [{ id: conversationId, title: 'Worked example', createdAt: now }] }))
  await page.route('**/api/v1/tutor/conversations/*/messages?*', (route) => route.fulfill({ json: {
    total: 1, offset: 0, limit: 50, items: [{
      id: randomUUID(), role: 'assistant', createdAt: now,
      text: 'Use $x^2$.\n\n```python\nprint(2 ** 2)\n```\n\n<img src="https://example.test/should-not-load.png">',
    }],
  } }))
  await page.goto('/auth/register')
  await page.getByLabel('Display name').fill('Math Student')
  await page.getByLabel('Email').fill(`${randomUUID()}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.getByRole('link', { name: 'AI Tutor', exact: true }).click()
  await page.getByRole('button', { name: 'Worked example' }).click()
  await expect(page.locator('.markdown .katex')).toBeVisible()
  await expect(page.locator('.markdown pre code')).toHaveText('print(2 ** 2)')
  await expect(page.locator('.markdown img')).toHaveCount(0)
})

test('mobile and reduced-motion auth keep a usable form and a static privacy pose', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.goto('/auth/login')
  const mascot = page.locator('.auth-stage .mascot')
  await expect(page.getByLabel('Email')).toBeInViewport()
  await expect(page.getByLabel('Password', { exact: true })).toBeInViewport()
  await expect(mascot).toHaveAttribute('data-active', 'false')
  await capturePhase5(page, 'login-mobile-dark', true)
  await page.getByLabel('Password', { exact: true }).focus()
  await expect(mascot).toHaveAttribute('data-state', 'privacy')
  await expect(mascot.locator('[data-layer="eyelid"]').first()).toHaveCSS('opacity', '1')
  // No manual reduced-motion toggle on this page anymore - prefers-reduced-motion (emulated above) is the only
  // signal, and the mascot's data-active="false" already confirmed it's honored automatically.
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await page.getByRole('link', { name: 'Forgot password?' }).click()
  // The reset view is the same route component, so wait for it to render before
  // touching the form; otherwise fill() can land on the previous view's input,
  // which the route swap then throws away.
  await expect(page.getByRole('heading', { name: 'Reset your password' })).toBeVisible()
  // Registered before fill(), not immediately before click(): the local backend answers this request in well
  // under a millisecond (no I/O - an immediate 503 when email delivery isn't configured), which can otherwise
  // race Playwright's own listener-registration round trip and miss the response entirely.
  const recovery = page.waitForResponse((response) => response.url().endsWith('/api/v1/auth/forgot-password'))
  await page.getByLabel('Email').fill(`${randomUUID()}@example.test`)
  await page.getByRole('button', { name: 'Request reset' }).click()
  const outcome = await recovery
  if (outcome.status() === 202) await expect(page.locator('.auth-form [role="status"]')).toBeVisible()
  else {
    expect(outcome.status()).toBe(503)
    await expect(page.getByRole('alert')).toContainText('Password reset email delivery is not configured')
  }
  await page.goto('/auth/reset#email=student%40example.test&token=invalid')
  await expect(page.getByLabel('Email')).toHaveValue('student@example.test')
  await expect(page).toHaveURL(/\/auth\/reset$/)
  await expect(page.getByLabel('New password', { exact: true })).toHaveAttribute('autocomplete', 'new-password')
})

test('pending registration shows the code form and verifies without exposing the password in the URL', async ({ page }) => {
  const email = `${randomUUID()}@example.test`
  const password = `Browser-${randomUUID()}`
  await page.route('**/api/v1/auth/register', (route) =>
    route.fulfill({ status: 202, json: { verificationRequired: true, email } }))
  await page.route('**/api/v1/auth/verify-email', async (route) => {
    expect(route.request().postDataJSON()).toEqual({ email, code: '001234', password })
    await route.fulfill({ status: 400, json: { code: 'invalid_verification_code', detail: 'The code is invalid or has expired.' } })
  })
  await page.goto('/auth/register')
  await page.getByLabel('Display name').fill('Verification Student')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByRole('heading', { name: 'Verify your email' })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Resend code in/ })).toBeDisabled()
  await page.getByLabel('Verification code').fill('001234')
  await page.getByRole('button', { name: 'Verify email', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('The code is invalid or has expired.')
  await expect(page).toHaveURL(/\/auth\/register$/)
  await page.getByRole('link', { name: 'Back to sign in' }).click()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
})

test('an unverified login can request a new code and shows the server cooldown', async ({ page }) => {
  const email = `${randomUUID()}@example.test`
  await page.route('**/api/v1/auth/login', (route) => route.fulfill({
    status: 403, json: { code: 'email_verification_required' },
  }))
  await page.route('**/api/v1/auth/resend-verification', async (route) => {
    expect(route.request().postDataJSON()).toEqual({ email })
    await route.fulfill({
      status: 202,
      json: { message: 'If the account needs verification, check your email for a code.', resendCooldownSeconds: 40 },
    })
  })
  await page.goto('/auth/login')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Verify your email' })).toBeVisible()
  await page.getByLabel('Verification code').fill('001234')
  await page.getByRole('button', { name: 'Resend code', exact: true }).click()
  await expect(page.locator('.auth-form [role="status"]')).toContainText('check your email for a code')
  await expect(page.getByRole('button', { name: /^Resend code in (40|3\d)s/ })).toBeDisabled()
  await expect(page.getByLabel('Verification code')).toBeEmpty()
})

test('password recovery handles an incomplete link and shows success after reset', async ({ page }) => {
  const email = `${randomUUID()}@example.test`
  const password = `Browser-${randomUUID()}`
  const token = 'fixture-reset-token'
  await page.route('**/api/v1/auth/forgot-password', async (route) => {
    expect(route.request().postDataJSON()).toEqual({ email })
    await route.fulfill({ status: 202, json: { message: 'If the account is eligible, follow the password reset instructions.' } })
  })
  await page.route('**/api/v1/auth/reset-password', async (route) => {
    expect(route.request().postDataJSON()).toEqual({ email, password, token })
    await route.fulfill({ status: 204 })
  })
  await page.goto('/auth/reset')
  await expect(page.getByRole('alert')).toContainText('This reset link is incomplete.')
  await expect(page.getByRole('button', { name: 'Set new password' })).toHaveCount(0)
  await page.getByRole('link', { name: 'Request a new reset link' }).click()
  await page.getByLabel('Email').fill(email)
  await page.getByRole('button', { name: 'Request reset' }).click()
  await expect(page.locator('.auth-form [role="status"]')).toContainText('If the account is eligible')
  await page.goto(`/auth/reset#email=${encodeURIComponent(email)}&token=${token}`)
  await expect(page.getByLabel('Email')).toHaveValue(email)
  await expect(page.getByLabel('Email')).not.toBeEditable()
  await expect(page).toHaveURL(/\/auth\/reset$/)
  await page.getByLabel('New password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Set new password' }).click()
  await expect(page).toHaveURL(/\/auth\/login$/)
  await expect(page.locator('.auth-form [role="status"]')).toContainText('Password updated.')
})

test('mascot motion stops outside the viewport and while the tab is hidden', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/auth/login')
  const mascot = page.locator('.auth-stage .mascot')
  await expect(mascot).toHaveAttribute('data-active', 'true')
  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { configurable: true, value: true })
    document.dispatchEvent(new Event('visibilitychange'))
  })
  await expect(mascot).toHaveAttribute('data-active', 'false')
  await page.evaluate(() => {
    Reflect.deleteProperty(document, 'hidden')
    document.dispatchEvent(new Event('visibilitychange'))
  })
  await expect(mascot).toHaveAttribute('data-active', 'true')
  await page.setViewportSize({ width: 375, height: 540 })
  await expect(mascot).toHaveAttribute('data-active', 'false')
  await mascot.scrollIntoViewIfNeeded()
  await expect(mascot).toHaveAttribute('data-active', 'true')
})
