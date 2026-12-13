import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'

const notFoundHeading = "Oops! This page doesn't exist."
const apiBase = process.env.VITE_API_BASE_URL ?? 'http://127.0.0.1:5080'

test('anonymous and student sessions see the 404 page and the API rejects administration', async ({ page }) => {
  await page.goto('/admin')
  await expect(page.getByRole('heading', { name: notFoundHeading })).toBeVisible()
  await expect(page.locator('input[type="email"]')).toHaveCount(0)
  await expect(page.getByText(/sign in with an administrator|admin access required/i)).toHaveCount(0)

  const email = `${randomUUID()}@example.test`
  const password = `Browser-${randomUUID()}`
  await page.goto('/auth/register')
  await page.getByLabel('Display name').fill('Route Privacy Student')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page).toHaveURL(/\/app$/)

  // Client-side flags are irrelevant: the same server session must not reveal
  // any administrative route.
  await page.evaluate(() => {
    localStorage.setItem('admin', 'true')
    localStorage.setItem('neurolearn.role', 'SuperAdmin')
    localStorage.setItem('neurolearn.session', 'signedIn')
  })
  for (const path of ['/admin', '/admin/users', '/app/admin', '/app/admin/audit']) {
    await page.goto(path)
    await expect(page.getByRole('heading', { name: notFoundHeading })).toBeVisible()
    await expect(page.getByText(/sign in with an administrator|admin access required/i)).toHaveCount(0)
  }

  // The same token receives 403 from the protected API, so route hiding is not
  // the security boundary.
  const login = await page.request.post(`${apiBase}/api/v1/auth/login`, {
    data: { email, password },
    headers: { 'X-NeuroLearn-Session': '1' },
  })
  expect(login.status()).toBe(200)
  const token = (await login.json()).accessToken as string
  const denied = await page.request.get(`${apiBase}/api/v1/admin/overview`, { headers: { Authorization: `Bearer ${token}` } })
  expect(denied.status()).toBe(403)
  const anonymous = await page.request.get(`${apiBase}/api/v1/admin/overview`)
  expect(anonymous.status()).toBe(401)
})
