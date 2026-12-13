import { create } from 'zustand'

export type AdminTheme = 'light' | 'dark'
export type AdminLanguage = 'en' | 'az' | 'tr'
export const adminLanguages: { code: AdminLanguage; name: string }[] = [
  { code: 'en', name: 'English' }, { code: 'az', name: 'Azərbaycanca' }, { code: 'tr', name: 'Türkçe' },
]

const key = 'neurolearn.admin-appearance'
type Stored = { theme: AdminTheme; language: AdminLanguage }

function read(): Stored {
  try {
    const saved = JSON.parse(localStorage.getItem(key) ?? '{}') as Partial<Stored>
    return {
      theme: saved.theme === 'dark' ? 'dark' : 'light',
      language: adminLanguages.some(({ code }) => code === saved.language) ? saved.language as AdminLanguage : 'en',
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
