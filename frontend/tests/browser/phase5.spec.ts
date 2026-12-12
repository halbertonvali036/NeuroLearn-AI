import { expect, test } from '@playwright/test'
import { capturePhase5 } from '../phase5Artifacts'

const routes = [
  ['/app', 'Welcome back, Alex'],
  ['/app/subjects', 'My Subjects'],
  ['/app/tutor', 'AI Tutor'],
  ['/app/documents', 'Smart Documents'],
  ['/app/map', 'Knowledge Map'],
  ['/app/planner', 'Study Planner'],
  ['/app/exams', 'Adaptive Exams'],
  ['/app/flashcards', 'Flashcards'],
  ['/app/focus', 'Focus Zone'],
  ['/app/analytics', 'Learning Analytics'],
  ['/app/accessibility', 'Accessibility'],
  ['/app/teacher', 'Teacher Portal'],
  ['/app/settings', 'Settings'],
] as const

for (const width of [375, 390, 768, 1024, 1440, 1920]) {
  test(`redesigned workspace fits at ${width}px in both themes`, async ({ page }) => {
    await page.setViewportSize({ width, height: 960 })
    await page.emulateMedia({ reducedMotion: 'reduce' })
    const errors: string[] = []
    page.on('pageerror', (error) => errors.push(error.message))
    const previewRoutes = width === 375 || width === 1440 ? routes : routes.slice(0, 7)
    await page.goto('/app')
    await expect(page.getByRole('heading', { name: 'Welcome back, Alex' })).toBeVisible()
    for (const dark of [false, true]) {
      if (dark) {
        await page.getByRole('button', { name: 'Toggle theme' }).click()
        await expect(page.locator('html')).toHaveClass(/dark/)
      }
      for (const [path, name] of previewRoutes) {
        await page.goto(path)
        await expect(page.getByRole('heading', { level: 1, name, exact: true })).toBeVisible()
        await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
        if (width === 1440 && path === '/app') await capturePhase5(page, `dashboard-${dark ? 'dark' : 'light'}`, true)
        if (width === 390 && dark && path === '/app') await capturePhase5(page, 'dashboard-mobile-dark')
        if (width === 1440 && dark && ['/app/tutor', '/app/documents', '/app/map', '/app/planner', '/app/exams'].includes(path)) {
          if (path === '/app/exams') await expect(page.getByRole('button', { name: 'Begin diagnostic' })).toBeEnabled()
          await capturePhase5(page, `${path.split('/').at(-1)}-dark`)
        }
      }
    }
    expect(errors).toEqual([])
  })
}

test('dashboard days link to the planner and document drop keeps the existing upload flow', async ({ page }) => {
  await page.goto('/app')
  const schedule = page.locator('.schedule-preview')
  const original = await schedule.getByRole('button', { pressed: true }).getAttribute('aria-label')
  await schedule.getByRole('button', { name: 'Next week' }).click()
  await expect(schedule.getByRole('button', { pressed: true })).not.toHaveAttribute('aria-label', original!)
  await schedule.getByRole('link', { name: 'Open study plan' }).click()
  await expect(page).toHaveURL(/\/app\/planner\?date=\d{4}-\d{2}-\d{2}$/)
  await page.goto('/app/documents')
  await page.getByRole('button', { name: 'Add document' }).click()
  await page.locator('.document-drop').evaluate((node) => {
    const dataTransfer = new DataTransfer()
    dataTransfer.items.add(new File(['Fictional notes from a drop.'], 'drop-notes.txt', { type: 'text/plain' }))
    node.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer }))
  })
  await page.getByRole('button', { name: 'Run demo processing' }).click()
  await expect(page.getByText('Fictional notes from a drop.')).toBeVisible()
})
