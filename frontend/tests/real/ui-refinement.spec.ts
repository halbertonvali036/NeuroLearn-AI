import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'

// These tests exercise preferences and real account persistence. Use known capabilities
// so their page reloads do not consume the local API's shared per-IP auth quota.
test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/auth/config', (route) => route.fulfill({
    json: { googleSignIn: false, emailRegistration: true, passwordRecovery: false },
  }))
})

test('Settings page preferences persist across reload', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.goto('/auth/register')
  await page.getByLabel('Display name').fill('Settings Student')
  await page.getByLabel('Email').fill(`${randomUUID()}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page).toHaveURL(/\/app$/)

  await page.goto('/app/settings')
  await expect(page.getByRole('heading', { name: 'Settings' })).toBeVisible()

  const themeSelects = page.locator('.settings-section select').filter({ hasText: 'System' })
  await themeSelects.first().selectOption('system')
  await page.getByLabel('Compact sidebar').check()
  await page.getByLabel('Deadline notifications').uncheck()
  await page.locator('#learning input[type="range"]').fill('45')
  await page.waitForTimeout(600) // each toggle queues its own sequential PUT; give the queue time to flush
  await page.reload()

  await expect(page.locator('.shell-compact')).toHaveCount(1)
  await expect(page.locator('#account')).toBeVisible()
  await page.locator('.settings-nav a[href="#appearance"]').click()
  await expect(themeSelects.first()).toHaveValue('system')
  await expect(page.getByLabel('Compact sidebar')).toBeChecked()
  await expect(page.getByLabel('Deadline notifications')).not.toBeChecked()
  await expect(page.locator('#learning input[type="range"]')).toHaveValue('45')
})

test('sidebar profile menu shows the real account and switches language', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.goto('/auth/register')
  await page.getByLabel('Display name').fill('Dropdown Student')
  await page.getByLabel('Email').fill(`${randomUUID()}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page).toHaveURL(/\/app$/)

  await page.getByRole('button', { name: 'Sidebar profile menu' }).click()
  await expect(page.getByRole('menu').getByText('Dropdown Student')).toBeVisible()
  await expect(page.getByRole('menu').getByText('Student', { exact: true })).toBeVisible()
  await page.getByRole('menuitem', { name: 'Language' }).hover()
  await page.getByRole('menuitemradio', { name: 'Azərbaycanca' }).click()
  await expect(page.locator('html')).toHaveAttribute('lang', 'az')
  await expect(page.getByRole('link', { name: 'Ayarlar' })).toBeVisible() // sidebar nav translated live
})

test('landing language selector works pre-auth, persists, and carries into login', async ({ page }) => {
  await page.goto('/')
  await page.getByLabel('Language').selectOption('tr')
  await expect(page.getByRole('heading', { name: /Daha akıllı öğren/ })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('heading', { name: /Daha akıllı öğren/ })).toBeVisible()
  await page.getByRole('link', { name: 'Giriş yap' }).first().click()
  await expect(page.getByRole('heading', { name: 'Tekrar hoş geldin' })).toBeVisible()
})

test('dashboard mascot tracks the pointer anywhere on the page, not just its own box', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.goto('/auth/register')
  await page.getByLabel('Display name').fill('Tracking Student')
  await page.getByLabel('Email').fill(`${randomUUID()}@example.test`)
  await page.getByLabel('Password', { exact: true }).fill(`Browser-${randomUUID()}`)
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page).toHaveURL(/\/app$/)

  const mascot = page.locator('.dashboard-mascot .mascot')
  await expect.poll(() => mascot.getAttribute('data-state')).toBe('idle')
  const gaze = () => mascot.locator('[data-layer="gaze"]').first().evaluate((node) => getComputedStyle(node).transform)
  const initial = await gaze()
  // Move far outside the mascot's own bounding box (near the sidebar), proving tracking is page-wide,
  // not scoped to the mascot's own container.
  await page.mouse.move(10, 20)
  await expect.poll(gaze).not.toBe(initial)
})
