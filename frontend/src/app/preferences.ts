import type { Language, Preferences } from '../domain/models'
import { useApp } from './store'

export const languages: { code: Language; name: string }[] = [
  { code: 'en', name: 'English' }, { code: 'az', name: 'Azərbaycanca' }, { code: 'tr', name: 'Türkçe' },
]

export function usePreferences() {
  const preferences = useApp((state) => state.workspace.preferences)
  const update = useApp((state) => state.update)
  const set = (change: Partial<Preferences>) => update((workspace) => ({ ...workspace, preferences: { ...workspace.preferences, ...change } }))
  return { preferences, set }
}
