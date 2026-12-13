import type { Language, Preferences } from '../domain/models'
import { create } from 'zustand'
import { getSessionRevision, notifyApiError, useApp } from './store'
import { backendMode, http } from '../services/http'

export const languages: { code: Language; name: string }[] = [
  { code: 'en', name: 'English' }, { code: 'az', name: 'Azərbaycanca' }, { code: 'tr', name: 'Türkçe' },
]

type PublicPreferences = Pick<Preferences, 'theme' | 'language' | 'motion'>
const publicKey = 'neurolearn.public-appearance'
function readPublicAppearance(): PublicPreferences {
  const defaults: PublicPreferences = { theme: 'dark', language: 'en', motion: false }
  try {
    const saved = JSON.parse(localStorage.getItem(publicKey) ?? '{}')
    return {
      theme: saved.theme === 'light' || saved.theme === 'system' ? saved.theme : defaults.theme,
      language: languages.find(({ code }) => code === saved.language)?.code ?? defaults.language,
      motion: saved.motion === true,
    }
  } catch { return defaults }
}
export const usePublicAppearance = create<{ preferences: PublicPreferences; set: (change: Partial<PublicPreferences>) => void }>((set, get) => ({
  preferences: readPublicAppearance(),
  set(change) {
    const preferences = { ...get().preferences, ...change }
    set({ preferences })
    try { localStorage.setItem(publicKey, JSON.stringify(preferences)) } catch { /* Keep the preference for this visit. */ }
  },
}))

export function usePreferences() {
  const preferences = useApp((state) => state.workspace.preferences)
  const update = useApp((state) => state.update)
  const set = (change: Partial<Preferences>) => {
    if (backendMode) {
      const store = useApp.getState()
      const revision = getSessionRevision()
      // Apply optimistically so controlled inputs (checkboxes, selects) don't visibly revert while the PUT
      // and the subsequent workspace refresh are in flight - store.refresh() below reconciles with the
      // server's saved value once it lands, so this is never left out of sync for long.
      useApp.setState((current) => ({ workspace: { ...current.workspace, preferences: { ...current.workspace.preferences, ...change } } }))
      preferencesQueue = preferencesQueue.then(async () => {
        if (useApp.getState().session !== 'signedIn' || revision !== getSessionRevision()) return
        const preferences = await http.preferences({ ...useApp.getState().workspace.preferences, ...change })
        if (revision !== getSessionRevision()) return
        await store.refresh()
        return preferences
      }).catch(notifyApiError)
      return
    }
    update((workspace) => ({ ...workspace, preferences: { ...workspace.preferences, ...change } }))
  }
  return { preferences, set }
}

let preferencesQueue: Promise<unknown> = Promise.resolve()
