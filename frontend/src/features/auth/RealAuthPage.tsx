import { ArrowRight, Eye, EyeOff, LockKeyhole, Mail, UserRound } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { Button, ErrorState, Pill } from '../../components/ui'
import { useApp } from '../../app/store'
import { usePublicAppearance } from '../../app/preferences'
import { http } from '../../services/http'
import { homePathFor } from '../../services/roles'
import { useAuthMascot } from './authMascot'

export default function RealAuthPage() {
  const { page } = useParams()
  const { t } = useTranslation()
  const publicLanguage = usePublicAppearance((state) => state.preferences.language)
  const navigate = useNavigate()
  const heading = useRef<HTMLHeadingElement>(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [revealed, setRevealed] = useState(false)
  const [invalid, setInvalid] = useState(false)
  const [reset] = useState(() => new URLSearchParams(window.location.hash.slice(1)))
  const register = page === 'register'
  const forgot = page === 'forgot'
  const resetting = page === 'reset'
  const title = register ? 'Create your account' : forgot ? 'Reset your password' : resetting ? 'Choose a new password' : 'Welcome back'
  useAuthMascot(pending ? 'loading' : error || invalid ? 'error' : message ? 'celebrating' : 'idle')
  useEffect(() => { heading.current?.focus({ preventScroll: true }) }, [])

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending) return
    const data = new FormData(event.currentTarget)
    const email = String(data.get('email'))
    const password = String(data.get('password') ?? '')
    setPending(true)
    setError('')
    setInvalid(false)
    try {
      if (forgot) setMessage((await http.forgot(email)).message)
      else if (resetting) {
        await http.resetPassword(email, password, reset.get('token') ?? '')
        navigate('/auth/login', { replace: true })
      } else {
        const account = register
          ? await http.register(email, password, String(data.get('name')))
          : await http.login(email, password)
        useApp.getState().signedOut()
        const destination = homePathFor(account)
        // Administrators land straight in the panel; student and teacher
        // workspaces load their own dashboard data first.
        if (destination !== '/admin') {
          await useApp.getState().refresh()
          // A brand-new account always starts at the server default ("en"); carry over a language the visitor
          // deliberately picked pre-auth on the landing page. Only on register, never on login - an existing
          // user's own saved preference must never be silently overwritten by whatever a shared device happens
          // to have selected on the public site.
          if (register) {
            const workspace = useApp.getState().workspace
            if (publicLanguage !== workspace.preferences.language) {
              try {
                await http.preferences({ ...workspace.preferences, language: publicLanguage })
                await useApp.getState().refresh()
              } catch { /* Best-effort - the account still works fine in the server default language. */ }
            }
          }
        }
        navigate(destination, { replace: true, state: { greeted: true } })
      }
    } catch (failure) { setError(failure instanceof Error ? failure.message : t('The request could not be completed.')) }
    finally { setPending(false) }
  }

  return <div className="auth-form">
    <Pill tone="violet"><LockKeyhole size={13}/>{t('NeuroLearn account')}</Pill>
    <h1 ref={heading} tabIndex={-1}>{t(title)}</h1>
    <p className="muted">{t(forgot ? 'We’ll send a link if password reset delivery is available and your account is eligible.' : 'Use your private learning workspace.')}</p>
    <form className="form-stack" onSubmit={(event) => void submit(event)} onInvalid={() => setInvalid(true)} onChange={() => { setInvalid(false); setError('') }} aria-busy={pending}>
        {register && <div className="auth-field"><label htmlFor="auth-name">{t('Display name')}</label><div><UserRound size={17} aria-hidden="true"/><input id="auth-name" name="name" required minLength={2} maxLength={40} autoComplete="nickname" /></div></div>}
        <div className="auth-field"><label htmlFor="auth-email">{t('Email')}</label><div data-mascot-focus="attention"><Mail size={17} aria-hidden="true"/><input id="auth-email" name="email" type="email" placeholder="you@example.com" defaultValue={resetting ? reset.get('email') ?? '' : ''} required maxLength={254} autoComplete="email" /></div></div>
        {!forgot && <div className="auth-field"><label htmlFor="auth-password">{t(resetting ? 'New password' : 'Password')}</label><div data-mascot-focus="privacy">
          <LockKeyhole size={17} aria-hidden="true"/>
          <input id="auth-password" name="password" type={revealed ? 'text' : 'password'} required minLength={register || resetting ? 12 : undefined} maxLength={128} autoComplete={register || resetting ? 'new-password' : 'current-password'} aria-describedby={register || resetting ? 'auth-password-hint' : undefined}/>
          <Button type="button" size="icon" variant="ghost" aria-label={t(revealed ? 'Hide password' : 'Show password')} aria-controls="auth-password" onClick={() => setRevealed(!revealed)}>{revealed ? <EyeOff size={17}/> : <Eye size={17}/>}</Button>
        </div>{(register || resetting) && <small id="auth-password-hint">{t('Use at least 12 characters.')}</small>}</div>}
        {error && <ErrorState message={error} />}
        {message && <p className="explanation good" role="status">{message}</p>}
        <Button type="submit" variant="primary" disabled={pending}>{t(pending ? 'Working…' : register ? 'Create account' : forgot ? 'Request reset' : resetting ? 'Set new password' : 'Sign in')}<ArrowRight size={17}/></Button>
      </form>
      <div className="auth-links">
        <Link to={register || forgot || resetting ? '/auth/login' : '/auth/register'}>{t(register || forgot || resetting ? 'Sign in' : 'Create an account')}</Link>
        {!forgot && !resetting && <Link to="/auth/forgot">{t('Forgot password?')}</Link>}
      </div>
    </div>
}
