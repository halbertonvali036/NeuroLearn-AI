import { create } from 'zustand'
import { supportedLanguage } from '../../app/languages'
import type { Language as AdminLanguage } from '../../domain/models'

export { languages as adminLanguages } from '../../app/languages'
export type { AdminLanguage }
export type AdminTheme = 'light' | 'dark'

const key = 'neurolearn.admin-appearance'
type Stored = { theme: AdminTheme; language: AdminLanguage }

function read(): Stored {
  try {
    const saved = JSON.parse(localStorage.getItem(key) ?? '{}') as Partial<Stored>
    return {
      theme: saved.theme === 'dark' ? 'dark' : 'light',
      language: supportedLanguage(saved.language),
    }
  } catch { return { theme: 'light', language: 'en' } }
}

export const useAdminPreferences = create<Stored & { setTheme: (theme: AdminTheme) => void; setLanguage: (language: AdminLanguage) => void }>((set, get) => ({
  ...read(),
  setTheme: (theme) => { set({ theme }); persist({ ...get(), theme }) },
  setLanguage: (language) => { set({ language }); persist({ ...get(), language }) },
}))

function persist(value: Stored) {
  try { localStorage.setItem(key, JSON.stringify({ theme: value.theme, language: value.language })) } catch { /* Keep this visit. */ }
}
