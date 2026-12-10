import type { Language, Preferences } from '../domain/models'
import { getSessionRevision, notifyApiError, useApp } from './store'
import { backendMode, http } from '../services/http'

export const languages: { code: Language; name: string }[] = [
  { code: 'en', name: 'English' }, { code: 'az', name: 'Azərbaycanca' }, { code: 'tr', name: 'Türkçe' },
]

export function usePreferences() {
  const preferences = useApp((state) => state.workspace.preferences)
  const update = useApp((state) => state.update)
  const set = (change: Partial<Preferences>) => {
    if (backendMode) {
      const store = useApp.getState()
      const revision = getSessionRevision()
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
