import { ArrowRight, ShieldCheck } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useApp, useWorkspace } from '../../app/store'
import { Button, ErrorState, Pill } from '../../components/ui'
import { demoAuth } from '../../services/mock'
import { useAuthMascot } from './authMascot'

const variants = {
  login: { title: 'Welcome to your demo', description: 'Continue as a fictional student. No password or account is needed.', button: 'Enter workspace' },
  register: { title: 'Set up a demo profile', description: 'This creates a profile in this browser only. Use a fictional name.', button: 'Continue to onboarding' },
  onboarding: { title: 'Make it your workspace', description: 'Choose a fictional name and a goal for this demo.', button: 'Finish onboarding' },
  forgot: { title: 'Try demo recovery', description: 'There are no credentials to recover and no email will be sent.', button: 'Simulate recovery' },
}

export default function AuthPage() {
  const { page } = useParams()
  const { t } = useTranslation()
  const heading = useRef<HTMLHeadingElement>(null)
  const mode = page && Object.hasOwn(variants, page) ? page as keyof typeof variants : 'login'
  const content = variants[mode]
  const update = useApp((state) => state.update)
  const profile = useWorkspace().profile
  const navigate = useNavigate()
  const [recovered, setRecovered] = useState(false)
  const [failure, setFailure] = useState('')
  const [errors, setErrors] = useState<{ name?: string; goal?: string }>({})
  const [isSubmitting, setIsSubmitting] = useState(false)
  useAuthMascot(isSubmitting ? 'loading' : recovered ? 'celebrating' : failure || errors.name || errors.goal ? 'error' : 'idle')
  useEffect(() => { heading.current?.focus({ preventScroll: true }) }, [])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (isSubmitting) return
    const fields = new FormData(event.currentTarget)
    const name = String(fields.get('name') ?? '').trim()
    const goal = String(fields.get('goal') ?? profile?.goal ?? '').trim()
    setFailure('')
    if (mode !== 'forgot') {
      const nameError = name.length < 2 ? 'Enter a fictional name with at least two characters.'
        : name.length > 40 ? 'Use at most 40 characters for your name.' : undefined
      const goalError = goal.length > 120 ? 'Keep your goal under 120 characters.' : undefined
      setErrors({ name: nameError, goal: goalError })
      if (nameError || goalError) return
    }
    setIsSubmitting(true)
    try {
      if (mode === 'forgot') { await demoAuth.recover(); setRecovered(true); return }
      update((workspace) => ({ ...workspace, profile: demoAuth.enter({ name, goal }) }))
      navigate(mode === 'register' ? '/auth/onboarding' : '/app', { state: { greeted: true } })
    } catch { setFailure('The demo action could not be completed. Please try again.') }
    finally { setIsSubmitting(false) }
  }
  return <div className="auth-form">
        <Pill tone="violet"><ShieldCheck size={14} /> {t('Demo authentication')}</Pill>
        <h1 ref={heading} tabIndex={-1}>{t(content.title)}</h1><p className="muted">{t(content.description)}</p>
        {recovered ? <div className="stack" role="status"><p>{t('Demo recovery complete. There is no account to reset, and no message was sent.')}</p><Button variant="primary" asChild><Link to="/auth/login">{t('Return to demo sign-in')}</Link></Button></div> :
          <form className="form-stack" onSubmit={(event) => void submit(event)} aria-busy={isSubmitting} noValidate>
            {mode !== 'forgot' && <label data-mascot-focus="attention">{t('Fictional name')}<input name="name" defaultValue={profile?.name ?? (mode === 'login' ? 'Alex Morgan' : '')} maxLength={40} onChange={() => setErrors((current) => ({ ...current, name: undefined }))} aria-invalid={!!errors.name} aria-describedby={errors.name ? 'name-error' : undefined} />{errors.name && <span id="name-error" className="field-error" role="alert">{t(errors.name)}</span>}</label>}
            {mode === 'onboarding' && <label data-mascot-focus="attention">{t('Study goal (optional)')}<textarea name="goal" defaultValue={profile?.goal ?? ''} maxLength={120} onChange={() => setErrors((current) => ({ ...current, goal: undefined }))} aria-invalid={!!errors.goal} aria-describedby={errors.goal ? 'goal-error' : undefined} />{errors.goal && <span id="goal-error" className="field-error" role="alert">{t(errors.goal)}</span>}</label>}
            {failure && <ErrorState message={t(failure)} />}<Button type="submit" variant="primary" disabled={isSubmitting}>{t(isSubmitting ? 'Working…' : content.button)}<ArrowRight size={17} /></Button>
          </form>}
        <div className="auth-links">{mode === 'login' ? <><Link to="/auth/register">{t('Create a demo profile')}</Link><Link to="/auth/forgot">{t('Forgot password demo')}</Link></> : <Link to="/auth/login">{t('Back to demo sign-in')}</Link>}</div>
  </div>
}
