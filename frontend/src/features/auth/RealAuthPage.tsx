import { useQuery } from '@tanstack/react-query'
import { ArrowRight, Eye, EyeOff, KeyRound, LockKeyhole, Mail, UserRound } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom'
import { ConnectionStatus } from '../../components/ConnectionStatus'
import { Button, ErrorState, Pill } from '../../components/ui'
import { usePublicAppearance } from '../../app/preferences'
import { useApp } from '../../app/store'
import { HttpProblem, http } from '../../services/http'
import { homePathFor } from '../../services/roles'
import { useAuthMascot } from './authMascot'
import { GoogleButton, googleClientId } from './GoogleButton'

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
  const register = page === 'register'
  const [applyToTeach, setApplyToTeach] = useState(false)
  const forgot = page === 'forgot'
  const resetting = page === 'reset'
  const resetEmail = reset.get('email') ?? ''
  const resetToken = reset.get('token') ?? ''
  const missingResetLink = resetting && (!resetEmail || !resetToken)
  const authConfig = useQuery({
    queryKey: ['auth-config'], queryFn: http.authConfig, staleTime: 60_000, retry: false,
    enabled: !resetting || missingResetLink,
  })
  const googleAvailable = !!googleClientId && authConfig.data?.googleSignIn === true
  const passwordRecoveryAvailable = authConfig.data?.passwordRecovery === true
  const formWaiting = (register || forgot) && !authConfig.data
  const formDisabled = register ? authConfig.data?.emailRegistration === false : forgot && authConfig.data?.passwordRecovery === false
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
    const home = homePathFor(account)
    const destination = register && applyToTeach && home === '/app' ? '/app/teacher' : home
    // Administrators land straight in the panel; student and teacher
    // workspaces load their own dashboard data first.
    if (destination !== '/admin') await useApp.getState().refresh()
    navigate(destination, { replace: true, state: { greeted: true } })
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending || missingResetLink || formWaiting || formDisabled) return
    const data = new FormData(event.currentTarget)
    const email = String(data.get('email'))
    const password = String(data.get('password') ?? '')
    setPending(true)
    setError('')
    setMessage('')
    setInvalid(false)
    try {
      if (forgot) {
        await http.forgot(email)
        setMessage('If your account is eligible, you’ll receive a password reset link.')
      }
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
      setMessage('If this address needs verification, check your email for a code.')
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
    {pending && <ConnectionStatus />}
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
      {authConfig.data?.passwordRecovery === false ? <p className="muted">{t('A new code can’t be sent right now. You can still use a code you already received.')}</p> : <Button type="button" variant="ghost" disabled={pending || resendIn > 0} onClick={() => void resend()}>
        {resendIn > 0 ? t('Resend code in {{seconds}}s', { seconds: resendIn }) : t('Resend code')}
      </Button>}
    </form>
    <div className="auth-links">
      <Link to="/auth/login">{t('Back to sign in')}</Link>
      <Link to="/auth/forgot">{t('Forgot password?')}</Link>
    </div>
  </div>

  return <div className="auth-form">
    <Pill tone="violet"><LockKeyhole size={13}/>{t('NeuroLearn account')}</Pill>
    <h1 ref={heading} tabIndex={-1}>{t(title)}</h1>
    {!forgot && <p className="muted">{t('Use your private learning workspace.')}</p>}
    {forgot && passwordRecoveryAvailable && <p className="muted">{t('We’ll send a link if password reset delivery is available and your account is eligible.')}</p>}
    {!resetting && !authConfig.data && (authConfig.isPending || authConfig.isFetching
      ? <ConnectionStatus label={t('Checking sign-in options…')} />
      : <ErrorState message={t(authConfig.error instanceof HttpProblem && authConfig.error.status === 429
        ? 'Too many requests. Wait a moment and try again.' : 'Sign-in options couldn’t be checked.')} retry={() => void authConfig.refetch()} />)}
    {register && <div className="auth-intent">
      <label><input type="radio" name="intent" checked={!applyToTeach} onChange={() => setApplyToTeach(false)} />{t('Student')}</label>
      <label><input type="radio" name="intent" checked={applyToTeach} onChange={() => setApplyToTeach(true)} />{t('Apply to become a teacher')}</label>
      {applyToTeach && <small>{t('Only an administrator can approve teacher access. Your account keeps its current role until then.')}</small>}
    </div>}
    {!resetting && (!forgot || formDisabled) && googleAvailable && <>
      <GoogleButton disabled={pending} onCredential={(credential) => void google(credential)} onFailure={() => setError(t('Google sign-in could not be started.'))} />
      {!forgot && <div className="auth-email-divider">{t(register ? 'Sign up with email' : 'Sign in with email')}</div>}
    </>}
    {pending && <ConnectionStatus label={t('Working…')} />}
    {error && <ErrorState message={t(error)} />}
    {message && <p className="explanation good" role="status">{t(message)}</p>}
    {formDisabled && <div className="auth-availability" role="status" id="email-availability">
      <Mail size={18} aria-hidden="true" />
      <div><strong>{t(register ? 'Email sign-up is currently unavailable.' : 'Password reset email is currently unavailable.')}</strong>
        <p>{t(register ? 'We can’t send verification codes right now.' : 'We can’t send reset links right now.')} {googleAvailable && t(register ? 'You can create an account with Google.' : 'If you linked Google, use it to sign in above.')}</p>
      </div>
    </div>}
    {missingResetLink ? <ErrorState message={t(passwordRecoveryAvailable ? 'This reset link is incomplete. Request a new one.' : 'This reset link is incomplete.')} /> : !formWaiting && (
      <form className="form-stack" onSubmit={(event) => void submit(event)} onInvalid={() => setInvalid(true)} onChange={() => { setInvalid(false); setError('') }} aria-busy={pending}>
        <fieldset className="auth-fields" disabled={formDisabled} aria-describedby={formDisabled ? 'email-availability' : undefined}>
        {register && <div className="auth-field"><label htmlFor="auth-name">{t('Display name')}</label><div><UserRound size={17} aria-hidden="true"/><input id="auth-name" name="name" required minLength={2} maxLength={40} autoComplete="nickname" /></div></div>}
        <div className="auth-field"><label htmlFor="auth-email">{t('Email')}</label><div data-mascot-focus="attention"><Mail size={17} aria-hidden="true"/><input id="auth-email" name="email" type="email" placeholder="you@example.com" defaultValue={resetting ? resetEmail : ''} readOnly={resetting} required maxLength={254} autoComplete="email" /></div></div>
        {!forgot && <div className="auth-field"><label htmlFor="auth-password">{t(resetting ? 'New password' : 'Password')}</label><div data-mascot-focus="privacy">
          <LockKeyhole size={17} aria-hidden="true"/>
          <input id="auth-password" name="password" type={revealed ? 'text' : 'password'} required minLength={register || resetting ? 12 : undefined} maxLength={128} autoComplete={register || resetting ? 'new-password' : 'current-password'} aria-describedby={register || resetting ? 'auth-password-hint' : undefined}/>
          <Button type="button" size="icon" variant="ghost" aria-label={t(revealed ? 'Hide password' : 'Show password')} aria-controls="auth-password" onClick={() => setRevealed(!revealed)}>{revealed ? <EyeOff size={17}/> : <Eye size={17}/>}</Button>
        </div>{(register || resetting) && <small id="auth-password-hint">{t('Use at least 12 characters.')}</small>}</div>}
        </fieldset>
        <Button type="submit" variant="primary" disabled={pending || formDisabled}>{t(pending ? 'Working…' : register ? 'Create account' : forgot ? 'Request reset' : resetting ? 'Set new password' : 'Sign in')}<ArrowRight size={17}/></Button>
      </form>
    )}
    <div className="auth-links">
      <Link to={register || forgot || resetting ? '/auth/login' : '/auth/register'}>{t(register || forgot || resetting ? 'Sign in' : 'Create an account')}</Link>
      {!forgot && !resetting && <Link to="/auth/forgot">{t('Forgot password?')}</Link>}
      {resetting && passwordRecoveryAvailable && <Link to="/auth/forgot">{t('Request a new reset link')}</Link>}
    </div>
  </div>
}
