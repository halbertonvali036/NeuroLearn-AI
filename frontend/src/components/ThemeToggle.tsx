import { Moon, Sun } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { usePreferences, usePublicAppearance } from '../app/preferences'
import { backendMode } from '../services/http'
import { Button } from './ui'

export function ThemeToggle({ publicPage = false }: { publicPage?: boolean }) {
  const { t } = useTranslation()
  const workspace = usePreferences()
  const publicAppearance = usePublicAppearance()
  const { preferences, set } = backendMode && publicPage ? publicAppearance : workspace
  const Icon = preferences.theme === 'light' ? Moon : Sun
  return <Button size="icon" variant="ghost" aria-label={t('Toggle theme')} aria-pressed={preferences.theme === 'dark'} onClick={() => set({ theme: preferences.theme === 'light' ? 'dark' : 'light' })}><Icon size={19} /></Button>
}
