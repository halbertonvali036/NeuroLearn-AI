import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { Brand } from '../../components/Brand'
import { Button, ErrorState, Pill } from '../../components/ui'
import { useApp } from '../../app/store'
import { http } from '../../services/http'

export default function RealAuthPage() {
  const { page } = useParams()
  const navigate = useNavigate()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [reset] = useState(() => new URLSearchParams(window.location.hash.slice(1)))
  const register = page === 'register'
  const forgot = page === 'forgot'
  const resetting = page === 'reset'
  const title = register ? 'Create your account' : forgot ? 'Reset your password' : resetting ? 'Choose a new password' : 'Welcome back'

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending) return
    const data = new FormData(event.currentTarget)
    const email = String(data.get('email'))
    const password = String(data.get('password') ?? '')
    setPending(true)
    setError('')
    try {
      if (forgot) setMessage((await http.forgot(email)).message)
      else if (resetting) {
        await http.resetPassword(email, password, reset.get('token') ?? '')
        navigate('/auth/login', { replace: true })
      } else {
        if (register) await http.register(email, password, String(data.get('name')))
        else await http.login(email, password)
        useApp.getState().signedOut()
        await useApp.getState().refresh()
        navigate('/app', { replace: true })
      }
    } catch (failure) { setError(failure instanceof Error ? failure.message : 'The request could not be completed.') }
    finally { setPending(false) }
  }

  return <div className="public-page"><header className="public-nav"><Brand /></header><main className="auth-main">
    <section className="panel auth-card"><Pill tone="violet">NeuroLearn account</Pill><h1>{title}</h1>
      <p className="muted">{forgot ? 'We’ll send a link if password reset delivery is available and your account is eligible.' : 'Use your private learning workspace.'}</p>
      <form className="form-stack" onSubmit={(event) => void submit(event)}>
        {register && <label>Display name<input name="name" required minLength={2} maxLength={40} autoComplete="nickname" /></label>}
        <label>Email<input name="email" type="email" defaultValue={resetting ? reset.get('email') ?? '' : ''} required maxLength={254} autoComplete="email" /></label>
        {!forgot && <label>{resetting ? 'New password' : 'Password'}<input name="password" type="password" required minLength={register || resetting ? 12 : undefined} maxLength={128} autoComplete={register || resetting ? 'new-password' : 'current-password'} /></label>}
        {error && <ErrorState message={error} />}
        {message && <p role="status">{message}</p>}
        <Button type="submit" variant="primary" disabled={pending}>{pending ? 'Working…' : register ? 'Create account' : forgot ? 'Request reset' : resetting ? 'Set new password' : 'Sign in'}</Button>
      </form>
      <div className="actions auth-links">
        <Link to={register || forgot || resetting ? '/auth/login' : '/auth/register'}>{register || forgot || resetting ? 'Sign in' : 'Create an account'}</Link>
        {!forgot && !resetting && <Link to="/auth/forgot">Forgot password?</Link>}
      </div>
    </section>
  </main></div>
}
