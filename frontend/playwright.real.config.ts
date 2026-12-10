import { defineConfig } from '@playwright/test'

export default defineConfig({
  testDir: './tests/real',
  outputDir: 'real-test-results',
  workers: 1,
  timeout: 60_000,
  use: { baseURL: 'http://127.0.0.1:4174', browserName: 'chromium', trace: 'off' },
  webServer: {
    command: 'npm run dev -- --host 127.0.0.1 --port 4174 --strictPort',
    url: 'http://127.0.0.1:4174',
    env: { VITE_API_MODE: 'real', VITE_API_BASE_URL: process.env.VITE_API_BASE_URL ?? 'http://127.0.0.1:5080' },
    reuseExistingServer: false,
  },
})
