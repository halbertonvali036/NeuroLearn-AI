import { expect, test } from '@playwright/test'
import { capturePhase5 } from '../phase5Artifacts'

/**
 * Visual/interaction contract for the premium administration shell.
 *
 * These checks need a real Administrator or SuperAdmin account because the
 * panel has no mock mode. Configure ADMIN_TEST_EMAIL and ADMIN_TEST_PASSWORD
 * to run them; without both variables the suite is skipped rather than
 * weakened to a fake session.
 */
const email = process.env.ADMIN_TEST_EMAIL
const password = process.env.ADMIN_TEST_PASSWORD
const heading = "Oops! This page doesn't exist."

async function signIn(page: import('@playwright/test').Page) {
  await page.route('**/api/v1/auth/config', (route) => route.fulfill({
    json: { googleSignIn: false, emailRegistration: true, passwordRecovery: false },
  }))
  await page.goto('/auth/login')
  await page.getByLabel('Email').fill(email!)
  await page.getByLabel('Password', { exact: true }).fill(password!)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page).toHaveURL(/\/admin$/)
  await expect(page.getByRole('heading', { name: 'Overview', exact: true })).toBeVisible()
}

test.describe('premium administration design', () => {
  test.skip(!email || !password, 'Set ADMIN_TEST_EMAIL and ADMIN_TEST_PASSWORD to run the admin design checks.')

  test('shell, navigation, transitions and dialogs use the premium system', async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 1000 })
    await signIn(page)

    const shell = page.locator('.admin-shell')
    expect(await shell.evaluate((node) => getComputedStyle(node).getPropertyValue('--admin-sidebar').trim())).toBe('276px')
    await expect(page.locator('.admin-nav-link')).toHaveCount(11)
    await expect(page.locator('.admin-nav-active')).toHaveText('Overview')
    await expect(page.locator('.admin-stat').first()).toBeVisible()
    await capturePhase5(page, 'admin-overview-light', true)

    // Route changes replay a short entrance animation instead of remounting
    // the whole shell.
    await page.getByRole('link', { name: 'Users', exact: true }).click()
    await expect(page).toHaveURL(/\/admin\/users$/)
    const view = page.locator('.admin-view')
    await expect(view).toHaveCSS('animation-name', 'admin-view-in')

    // Tables, filters and the account dialog keep their functionality.
    await expect(page.locator('.admin-table')).toBeVisible()
    await page.locator('.admin-table tbody tr').first().getByRole('button', { name: /Manage account/ }).click()
    const dialog = page.locator('.admin-dialog')
    await expect(dialog).toHaveAttribute('data-state', 'open')
    expect(await dialog.evaluate((node) => getComputedStyle(node).animationName)).toBe('admin-dialog-in')
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()

    // Both themes are real: the shared tokens switch and survive navigation.
    await page.getByRole('button', { name: 'Theme', exact: true }).click()
    await expect(page.locator('html')).toHaveClass(/dark/)
    expect(await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--bg').trim())).toBe('#080510')
    await capturePhase5(page, 'admin-users-dark', true)
    await page.getByRole('link', { name: 'Settings', exact: true }).click()
    await expect(page.locator('html')).toHaveClass(/dark/)
    await page.getByRole('button', { name: 'Theme', exact: true }).click()
    await expect(page.locator('html')).not.toHaveClass(/dark/)
    expect(await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--bg').trim())).toBe('#f7f4fc')

    // The language switch keeps driving the existing translation table.
    await page.locator('.admin-language select').selectOption('az')
    await expect(page.locator('html')).toHaveAttribute('lang', 'az')

    // Verify the empty state with real data before testing the chart with sample points.
    await page.goto('/admin/ai')
    await expect(page.getByRole('heading', { name: 'Gündəlik həcm' })).toBeVisible()
    const usage = page.locator('.admin-panel').filter({ has: page.getByRole('heading', { name: 'Gündəlik həcm' }) })
    await expect(usage.locator('.admin-chart').or(usage.getByText('Hələ məlumat yoxdur'))).toBeVisible()
    await page.route('**/api/v1/admin/ai/usage?*', async (route) => {
      const response = await route.fetch()
      const data = await response.json()
      await route.fulfill({ response, json: { ...data, byDay: [{ date: '2026-12-15', requests: 4, failed: 1 }, { date: '2026-12-16', requests: 5, failed: 0 }] } })
    })
    await page.reload()
    await expect(page.locator('.recharts-surface').first()).toBeVisible()
    await expect(page.locator('.admin-chart')).toBeVisible()
  })

  test('mobile drawer and reduced motion stay usable', async ({ page, browser }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await signIn(page)

    await expect(page.getByRole('button', { name: 'Open menu', exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Open menu', exact: true }).click()
    await expect(page.locator('.admin-sidebar')).toHaveClass(/admin-sidebar-open/)
    // The open drawer drops the off-canvas translate entirely.
    await expect.poll(() => page.locator('.admin-sidebar').evaluate((node) => getComputedStyle(node).transform)).toBe('none')
    await capturePhase5(page, 'admin-mobile-drawer')
    await page.keyboard.press('Escape')
    await expect(page.locator('.admin-sidebar')).not.toHaveClass(/admin-sidebar-open/)
    await expect(page.getByRole('button', { name: 'Open menu', exact: true })).toBeFocused()
    for (const width of [375, 390, 768, 1024, 1440, 1920]) {
      await page.setViewportSize({ width, height: 844 })
      await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
    }
    await page.setViewportSize({ width: 390, height: 844 })

    await page.emulateMedia({ reducedMotion: 'reduce' })
    await page.goto('/admin/users')
    await expect(page.locator('.admin-table')).toBeVisible()
    expect(await page.locator('.admin-view').evaluate((node) => getComputedStyle(node).animationName)).toBe('none')
    expect(await page.locator('.admin-stat, .admin-table').first().evaluate((node) => getComputedStyle(node).animationName)).toBe('none')

    // Unauthorized visitors still receive only the animated 404, never the shell.
    // A separate context guarantees no shared session cookie/token.
    const anonymousContext = await browser.newContext()
    const anonymous = await anonymousContext.newPage()
    await anonymous.goto('/admin')
    await expect(anonymous.getByRole('heading', { name: heading })).toBeVisible()
    await expect(anonymous.locator('.admin-shell')).toHaveCount(0)
    await anonymousContext.close()
  })
})
