import { useQuery } from '@tanstack/react-query'
import { ArrowRight, Eye, EyeOff, KeyRound, LockKeyhole, Mail, UserRound } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom'
import { Button, ErrorState, Pill } from '../../components/ui'
import { usePublicAppearance } from '../../app/preferences'
import { useApp } from '../../app/store'
import { HttpProblem, http } from '../../services/http'
import { homePathFor } from '../../services/roles'
import { useAuthMascot } from './authMascot'
import { GoogleButton } from './GoogleButton'

function authError(failure: unknown) {
  if (failure instanceof HttpProblem && failure.status === 429) return 'Too many requests. Wait a moment and try again.'
  return failure instanceof Error ? failure.message : 'The request could not be completed.'
}

export default function RealAuthPage() {
  const { page } = useParams()
  const { t } = useTranslation()
  const publicLanguage = usePublicAppearance((state) => state.preferences.language)
  const location = useLocation()
  const navigate = useNavigate()
  const heading = useRef<HTMLHeadingElement>(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState(location.state?.passwordReset ? 'Password updated. Sign in with your new password.' : '')
  const [revealed, setRevealed] = useState(false)
  const [invalid, setInvalid] = useState(false)
  const [verification, setVerification] = useState<{ email: string; password: string } | null>(null)
  const [code, setCode] = useState('')
  const [resendUntil, setResendUntil] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [reset] = useState(() => new URLSearchParams(location.hash.slice(1)))
  // Defaults to "everything available" while loading so the page never flashes a falsely-restricted state -
  // only actually hides a path once the backend positively confirms it isn't configured in this environment.
  const authConfig = useQuery({ queryKey: ['auth-config'], queryFn: http.authConfig, staleTime: Infinity })
  const googleAvailable = authConfig.data?.googleSignIn ?? true
  const emailRegistrationAvailable = authConfig.data?.emailRegistration ?? true
  const passwordRecoveryAvailable = authConfig.data?.passwordRecovery ?? true
  const register = page === 'register'
  const forgot = page === 'forgot'
  const resetting = page === 'reset'
  const resetEmail = reset.get('email') ?? ''
  const resetToken = reset.get('token') ?? ''
  const missingResetLink = resetting && (!resetEmail || !resetToken)
  const verifying = verification !== null
  const title = verifying ? 'Verify your email' : register ? 'Create your account' : forgot ? 'Reset your password' : resetting ? 'Choose a new password' : 'Welcome back'
  useAuthMascot(pending ? 'loading' : error || invalid ? 'error' : message ? 'celebrating' : 'idle')
  useEffect(() => { heading.current?.focus({ preventScroll: true }) }, [verifying])
  useEffect(() => {
    if (resetting && window.location.hash)
      window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search)
  }, [resetting])

  useEffect(() => {
    if (resendUntil <= now) return
    const timer = window.setTimeout(() => setNow(Date.now()), 1000)
    return () => window.clearTimeout(timer)
  }, [resendUntil, now])
  const resendIn = Math.max(0, Math.ceil((resendUntil - now) / 1000))

  function startResendCooldown(seconds = 60) {
    const startedAt = Date.now()
    setNow(startedAt)
    setResendUntil(startedAt + seconds * 1000)
  }

  async function signedIn(account: Awaited<ReturnType<typeof http.login>>) {
    useApp.getState().signedOut()
    const destination = homePathFor(account)
    // Administrators land straight in the panel; student and teacher
    // workspaces load their own dashboard data first.
    if (destination !== '/admin') await useApp.getState().refresh()
    navigate(destination, { replace: true, state: { greeted: true } })
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending || missingResetLink) return
    const data = new FormData(event.currentTarget)
    const email = String(data.get('email'))
    const password = String(data.get('password') ?? '')
    setPending(true)
    setError('')
    setMessage('')
    setInvalid(false)
    try {
      if (forgot) setMessage((await http.forgot(email)).message)
      else if (resetting) {
        await http.resetPassword(resetEmail, password, resetToken)
        useApp.getState().signedOut()
        navigate('/auth/login', { replace: true, state: { passwordReset: true } })
      } else if (register) {
        const result = await http.register(email, password, String(data.get('name')), publicLanguage)
        if ('verificationRequired' in result) {
          setVerification({ email: result.email, password })
          startResendCooldown(result.resendCooldownSeconds)
          setMessage('If this address needs verification, check your email for a code. Already registered? Sign in or reset your password.')
          return
        }
        await signedIn(result)
      } else {
        await signedIn(await http.login(email, password))
      }
    } catch (failure) {
      if (failure instanceof HttpProblem && failure.code === 'email_verification_required') {
        setVerification({ email, password })
        startResendCooldown(0)
        setMessage('Confirm your email to finish signing in. We can send a new code.')
      } else setError(authError(failure))
    }
    finally { setPending(false) }
  }

  async function submitCode(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending || !verification || code.length !== 6) return
    setPending(true)
    setError('')
    try { await signedIn(await http.verifyEmail(verification.email, code, verification.password)) }
    catch (failure) {
      setError(authError(failure))
    }
    finally { setPending(false) }
  }

  async function resend() {
    if (pending || !verification || resendIn > 0) return
    setPending(true)
    setError('')
    try {
      const result = await http.resendVerification(verification.email)
      setCode('')
      setMessage(result.message)
      startResendCooldown(result.resendCooldownSeconds)
    } catch (failure) { setError(authError(failure)) }
    finally { setPending(false) }
  }

  async function google(credential: string) {
    if (pending) return
    setPending(true)
    setError('')
    setInvalid(false)
    try { await signedIn(await http.google(credential)) }
    catch (failure) { setError(authError(failure)) }
    finally { setPending(false) }
  }

  if (verifying) return <div className="auth-form">
    <Pill tone="violet"><KeyRound size={13}/>{t('NeuroLearn account')}</Pill>
    <h1 ref={heading} tabIndex={-1}>{t(title)}</h1>
    <p className="muted">{t('Enter the six-digit code for {{email}}.', { email: verification.email })}</p>
    <form className="form-stack" onSubmit={(event) => void submitCode(event)} aria-busy={pending}>
      <div className="auth-field"><label htmlFor="auth-code">{t('Verification code')}</label><div data-mascot-focus="attention">
        <KeyRound size={17} aria-hidden="true"/>
        <input id="auth-code" name="code" value={code} onChange={(event) => setCode(event.target.value.replace(/\D/g, '').slice(0, 6))}
          inputMode="numeric" pattern="[0-9]{6}" maxLength={6} required autoComplete="one-time-code"
          className="auth-code-input" aria-describedby="auth-code-hint" />
      </div><small id="auth-code-hint">{t('Use the most recent code. Check spam if you don’t see it.')}</small></div>
      {error && <ErrorState message={t(error)} />}
      {message && <p className="explanation good" role="status">{t(message)}</p>}
      <Button type="submit" variant="primary" disabled={pending || code.length !== 6}>{t(pending ? 'Working…' : 'Verify email')}<ArrowRight size={17}/></Button>
      <Button type="button" variant="ghost" disabled={pending || resendIn > 0} onClick={() => void resend()}>
        {resendIn > 0 ? t('Resend code in {{seconds}}s', { seconds: resendIn }) : t('Resend code')}
      </Button>
    </form>
    <div className="auth-links">
      <Link to="/auth/login">{t('Back to sign in')}</Link>
      <Link to="/auth/forgot">{t('Forgot password?')}</Link>
    </div>
  </div>

  // Reset itself stays available even when "request a new link" is off - a link already delivered doesn't
  // depend on email being configured right now, only requesting one does.
  const formDisabled = (register && !emailRegistrationAvailable) || (forgot && !passwordRecoveryAvailable)
  return <div className="auth-form">
    <Pill tone="violet"><LockKeyhole size={13}/>{t('NeuroLearn account')}</Pill>
    <h1 ref={heading} tabIndex={-1}>{t(title)}</h1>
    <p className="muted">{t(forgot ? 'We’ll send a link if password reset delivery is available and your account is eligible.' : 'Use your private learning workspace.')}</p>
    {forgot && passwordRecoveryAvailable && <p className="muted">{t('If you only use Google to sign in, continue with Google on the sign-in page.')}</p>}
    {!forgot && !resetting && googleAvailable && <GoogleButton onCredential={(credential) => void google(credential)} onFailure={() => setError(t('Google sign-in could not be started.'))} />}
    {formDisabled ? (
      <p className="muted" role="status">
        {t(register
          ? 'Email sign-up isn’t available in this environment yet. Continue with Google above to create your account instantly.'
          : 'Password reset email isn’t available in this environment yet. If you signed up with Google, continue with Google on the sign-in page instead.')}
      </p>
    ) : missingResetLink ? <ErrorState message={t('This reset link is incomplete. Request a new one.')} /> : (
      <form className="form-stack" onSubmit={(event) => void submit(event)} onInvalid={() => setInvalid(true)} onChange={() => { setInvalid(false); setError('') }} aria-busy={pending}>
        {register && <div className="auth-field"><label htmlFor="auth-name">{t('Display name')}</label><div><UserRound size={17} aria-hidden="true"/><input id="auth-name" name="name" required minLength={2} maxLength={40} autoComplete="nickname" /></div></div>}
        <div className="auth-field"><label htmlFor="auth-email">{t('Email')}</label><div data-mascot-focus="attention"><Mail size={17} aria-hidden="true"/><input id="auth-email" name="email" type="email" placeholder="you@example.com" defaultValue={resetting ? resetEmail : ''} readOnly={resetting} required maxLength={254} autoComplete="email" /></div></div>
        {!forgot && <div className="auth-field"><label htmlFor="auth-password">{t(resetting ? 'New password' : 'Password')}</label><div data-mascot-focus="privacy">
          <LockKeyhole size={17} aria-hidden="true"/>
          <input id="auth-password" name="password" type={revealed ? 'text' : 'password'} required minLength={register || resetting ? 12 : undefined} maxLength={128} autoComplete={register || resetting ? 'new-password' : 'current-password'} aria-describedby={register || resetting ? 'auth-password-hint' : undefined}/>
          <Button type="button" size="icon" variant="ghost" aria-label={t(revealed ? 'Hide password' : 'Show password')} aria-controls="auth-password" onClick={() => setRevealed(!revealed)}>{revealed ? <EyeOff size={17}/> : <Eye size={17}/>}</Button>
        </div>{(register || resetting) && <small id="auth-password-hint">{t('Use at least 12 characters.')}</small>}</div>}
        {error && <ErrorState message={t(error)} />}
        {message && <p className="explanation good" role="status">{t(message)}</p>}
        <Button type="submit" variant="primary" disabled={pending}>{t(pending ? 'Working…' : register ? 'Create account' : forgot ? 'Request reset' : resetting ? 'Set new password' : 'Sign in')}<ArrowRight size={17}/></Button>
      </form>
    )}
    <div className="auth-links">
      <Link to={register || forgot || resetting ? '/auth/login' : '/auth/register'}>{t(register || forgot || resetting ? 'Sign in' : 'Create an account')}</Link>
      {!forgot && !resetting && passwordRecoveryAvailable && <Link to="/auth/forgot">{t('Forgot password?')}</Link>}
      {resetting && <Link to="/auth/forgot">{t('Request a new reset link')}</Link>}
    </div>
  </div>
}
