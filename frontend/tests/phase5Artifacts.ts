import { join } from 'node:path'
import type { Page } from '@playwright/test'

export async function capturePhase5(page: Page, name: string, fullPage = false) {
  const directory = process.env.PHASE5_SCREENSHOTS
  if (!directory) return
  await page.evaluate(async () => {
    await document.fonts.ready
    await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)))
  })
  await page.screenshot({ path: join(directory, `${name}.jpg`), fullPage, type: 'jpeg', quality: 84, scale: 'css', animations: 'disabled' })
}
