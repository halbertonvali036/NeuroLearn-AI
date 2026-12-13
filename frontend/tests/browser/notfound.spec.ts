import { expect, test, type Page } from '@playwright/test'
import { join } from 'node:path'

const notFoundHeading = "Oops! This page doesn't exist."

async function capture(page: Page, name: string) {
  const directory = process.env.PHASE5_SCREENSHOTS
  if (!directory) return
  await page.evaluate(() => document.fonts.ready)
  // Let the arrival animation settle while the head-shake is still in progress.
  await page.waitForTimeout(850)
  await page.screenshot({ path: join(directory, `${name}.jpg`), type: 'jpeg', quality: 86, scale: 'css', animations: 'allow' })
}

test('unknown and administrative routes show only the animated 404 page', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 960 })
  await page.goto('/this-page-does-not-exist')

  await expect(page.getByRole('heading', { name: notFoundHeading })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Back to Home' })).toBeVisible()
  await expect(page.getByRole('textbox')).toHaveCount(0)
  await expect(page.getByText(/admin|restricted|permission/i)).toHaveCount(0)
  await expect(page.locator('.notfound-code')).toHaveText('404')

  const mascot = page.locator('.notfound-robot .mascot')
  await expect(mascot).toHaveAttribute('data-state', 'declining')
  await expect(mascot).toHaveAttribute('data-active', 'true')
  const head = mascot.locator('.mascot-head')
  expect(await head.evaluate((node) => getComputedStyle(node).animationName)).toBe('mascot-decline')
  expect(await head.evaluate((node) => getComputedStyle(node).animationIterationCount)).toBe('1')
  expect(await head.evaluate((node) => getComputedStyle(node).animationDuration)).toBe('2.6s')
  // The head must move on its own; the body is not rotated to fake it.
  expect(await mascot.locator('.mascot-body').evaluate((node) => getComputedStyle(node).animationName)).not.toContain('mascot-decline')
  await expect.poll(async () => Math.abs(parseFloat(await head.evaluate((node) => getComputedStyle(node).rotate)) || 0), { timeout: 2000 })
    .toBeGreaterThan(0.5)
  await capture(page, 'notfound-desktop')

  await page.getByRole('link', { name: 'Back to Home' }).click()
  await expect(page).toHaveURL(/\/$/)

  // Anonymous visitors get the same page for every administrative prefix and
  // never see an administrator sign-in form or an access notice.
  for (const path of ['/admin', '/admin/users', '/app/admin', '/app/admin/settings']) {
    await page.goto(path)
    await expect(page.getByRole('heading', { name: notFoundHeading })).toBeVisible()
    await expect(page.getByRole('textbox')).toHaveCount(0)
    await expect(page.getByText(/admin access|administration sign in|sign in with an administrator/i)).toHaveCount(0)
  }
})

test('the 404 page is responsive, accessible and still under reduced motion', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/missing')
  await expect(page.getByRole('heading', { name: notFoundHeading })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Back to Home' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Back to Home' })).toBeInViewport()
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
  await capture(page, 'notfound-mobile')

  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.goto('/also-missing')
  const mascot = page.locator('.notfound-robot .mascot')
  await expect(page.getByRole('heading', { name: notFoundHeading })).toBeVisible()
  await expect(mascot).toHaveAttribute('data-active', 'false')
  expect(await mascot.locator('.mascot-head').evaluate((node) => getComputedStyle(node).animationName)).toBe('none')
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390)
})
