import { ArrowLeft, BookOpen, Languages, Moon, Sun } from 'lucide-react'
import { useCallback, useState, type FocusEvent, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router-dom'
import { languages, usePreferences, usePublicAppearance } from '../../app/preferences'
import { Brand } from '../../components/Brand'
import type { MascotState } from '../../components/Mascot'
import { MascotStage } from '../../components/MascotStage'
import { Button } from '../../components/ui'
import type { Language } from '../../domain/models'
import { backendMode } from '../../services/http'
import { AuthMascotContext } from './authMascot'

type FieldAttention = 'attention' | 'privacy'
const attentionFor = (target: EventTarget | null) => target instanceof HTMLElement
  ? target.closest<HTMLElement>('[data-mascot-focus]')?.dataset.mascotFocus as FieldAttention | undefined : undefined

export default function AuthLayout({ children }: { children: ReactNode }) {
  const { t } = useTranslation()
  const location = useLocation()
  const workspace = usePreferences()
  const publicAppearance = usePublicAppearance()
  const { preferences, set } = backendMode ? publicAppearance : workspace
  const [reaction, setReaction] = useState<{ key: string; state: MascotState }>()
  const [field, setField] = useState<{ key: string; state?: FieldAttention }>()
  const report = useCallback((state: MascotState) => setReaction({ key: location.key, state }), [location.key])
  const updateAttention = (target: FocusEvent['target'] | FocusEvent['relatedTarget']) =>
    setField({ key: location.key, state: attentionFor(target) })
  const focus = field?.key === location.key ? field.state : undefined
  const response = reaction?.key === location.key ? reaction.state : 'idle'
  const pose = focus === 'privacy' ? 'privacy' : response === 'idle' ? focus ?? 'idle' : response
  const Theme = preferences.theme === 'dark' ? Sun : Moon
  return <main className="auth-experience">
    <section className="auth-atelier" aria-label="NeuroLearn AI">
      <div className="auth-atelier-top"><Brand /><span>RYZE HACKS 2026</span></div>
      {/* No manual play/pause control here - the mascot animates automatically and still honors the OS-level
          prefers-reduced-motion signal internally (see Mascot.tsx), it's just no longer a user-facing toggle
          on this page. */}
      <div className="auth-stage"><MascotStage state={pose} tracking /></div>
      <div className="auth-brand-copy">
        <p className="eyebrow"><BookOpen size={15} /> {t('Your learning companion')}</p>
        <p className="auth-tagline">{t('Learn smarter.')} <em>{t('Grow faster.')}</em></p>
        <p>{t('A clearer path from what you know to what you can learn next.')}</p>
      </div>
    </section>
    <section className="auth-console" aria-label={t('NeuroLearn account')}>
      <header className="auth-controls">
        <Link to="/" className="text-link"><ArrowLeft size={17} /> {t('Home')}</Link>
        <div className="actions">
          <label className="auth-language"><Languages size={17} aria-hidden="true"/><span className="sr-only">{t('Language')}</span>
            <select value={preferences.language} onChange={(event) => set({ language: event.target.value as Language })}>
              {languages.map(({ code }) => <option key={code} value={code}>{code.toUpperCase()}</option>)}
            </select>
          </label>
          <Button size="icon" variant="ghost" aria-label={t('Toggle theme')} aria-pressed={preferences.theme === 'dark'} onClick={() => set({ theme: preferences.theme === 'dark' ? 'light' : 'dark' })}><Theme size={18}/></Button>
        </div>
      </header>
      <div className="auth-form-slot" onFocusCapture={(event) => updateAttention(event.target)} onBlurCapture={(event) => updateAttention(event.relatedTarget)}>
        <AuthMascotContext.Provider value={report}>{children}</AuthMascotContext.Provider>
      </div>
      <footer className="auth-footer"><span>NeuroLearn AI</span><span>{t('Team Inception · Ryze Hacks 2026')}</span></footer>
    </section>
  </main>
}
