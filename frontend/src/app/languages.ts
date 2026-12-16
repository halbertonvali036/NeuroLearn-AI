import type { Language, Workspace } from '../domain/models'

export const languages: { code: Language; name: string }[] = [
  { code: 'en', name: 'English' }, { code: 'es', name: 'Español' }, { code: 'tr', name: 'Türkçe' },
]

export function supportedLanguage(value: unknown): Language {
  return languages.find(({ code }) => code === value)?.code ?? 'en'
}

export function withLanguageFallback(workspace: Workspace): Workspace {
  const { preferences } = workspace
  const language = supportedLanguage(preferences.language)
  return language === preferences.language ? workspace : { ...workspace, preferences: { ...preferences, language } }
}
