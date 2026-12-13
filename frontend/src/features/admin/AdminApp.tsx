import { Bot, LogIn, ShieldCheck } from 'lucide-react'
import { Suspense, useEffect, useLayoutEffect, useState, type FormEvent } from 'react'
import { Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { Button, ErrorState, Skeleton } from '../../components/ui'
import { backendMode } from '../../services/http'
import AdminLayout from './AdminLayout'
import AdminOverviewPage from './AdminOverviewPage'
import AdminUsersPage from './AdminUsersPage'
import AdminRolesPage from './AdminRolesPage'
import AdminTeachersPage from './AdminTeachersPage'
import AdminAiPage from './AdminAiPage'
import AdminDocumentsPage from './AdminDocumentsPage'
import AdminHealthPage from './AdminHealthPage'
import AdminAuditPage from './AdminAuditPage'
import AdminAnnouncementsPage from './AdminAnnouncementsPage'
import AdminFeedbackPage from './AdminFeedbackPage'
import AdminSettingsPage from './AdminSettingsPage'
import { useAdminAuth } from './auth'
import { adminLanguages, useAdminPreferences } from './preferences'
import { useAdminT } from './i18n'
import './admin.css'

export default function AdminApp() {
  const theme = useAdminPreferences((state) => state.theme)
  const language = useAdminPreferences((state) => state.language)
  useLayoutEffect(() => {
    const root = document.documentElement
    root.classList.toggle('dark', theme === 'dark')
    root.classList.remove('high-contrast', 'reduce-motion', 'reading-spacing')
    root.style.fontSize = '100%'
    root.lang = language
    document.body.classList.add('admin-body')
    return () => document.body.classList.remove('admin-body')
  }, [theme, language])
  if (!backendMode) return <AdminUnavailable />
  return <Suspense fallback={<div className="admin-route-state"><Skeleton label="Loading administration" /></div>}>
    <Routes>
      <Route path="login" element={<AdminLoginPage />} />
      <Route path="*" element={<AdminGate />} />
    </Routes>
  </Suspense>
}

function AdminGate() {
  const t = useAdminT()
  const session = useAdminAuth((state) => state.session)
  const error = useAdminAuth((state) => state.error)
  const restore = useAdminAuth((state) => state.restore)
  const signOut = useAdminAuth((state) => state.signOut)
  useEffect(() => {
    if (useAdminAuth.getState().session === 'loading') void restore()
  }, [restore])
  if (session === 'loading') return <div className="admin-route-state"><Skeleton label={t('Restoring the administration session')} /></div>
  if (session === 'signedOut' || session === 'denied') return <Navigate to="/admin/login" replace />
  if (session === 'error') return <div className="admin-route-state">
    <ErrorState message={error ?? t('The request could not be completed.')} retry={() => void restore()} />
    <Button onClick={() => void signOut()}>{t('Sign out')}</Button>
  </div>
  return <AdminLayout>
    <Routes>
      <Route index element={<AdminOverviewPage />} />
      <Route path="users" element={<AdminUsersPage />} />
      <Route path="roles" element={<AdminRolesPage />} />
      <Route path="teachers" element={<AdminTeachersPage />} />
      <Route path="ai" element={<AdminAiPage />} />
      <Route path="documents" element={<AdminDocumentsPage />} />
      <Route path="health" element={<AdminHealthPage />} />
      <Route path="audit" element={<AdminAuditPage />} />
      <Route path="announcements" element={<AdminAnnouncementsPage />} />
      <Route path="feedback" element={<AdminFeedbackPage />} />
      <Route path="settings" element={<AdminSettingsPage />} />
      <Route path="*" element={<Navigate to="/admin" replace />} />
    </Routes>
  </AdminLayout>
}

function AdminLoginPage() {
  const t = useAdminT()
  const location = useLocation()
  const session = useAdminAuth((state) => state.session)
  const error = useAdminAuth((state) => state.error)
  const signIn = useAdminAuth((state) => state.signIn)
  const restore = useAdminAuth((state) => state.restore)
  const signOut = useAdminAuth((state) => state.signOut)
  const { theme, language, setTheme, setLanguage } = useAdminPreferences()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [pending, setPending] = useState(false)
  const [failure, setFailure] = useState('')
  const denied = session === 'denied' || (location.state as { denied?: boolean } | null)?.denied
  useEffect(() => {
    if (useAdminAuth.getState().session === 'loading') void restore()
  }, [restore])
  if (session === 'signedIn') return <Navigate to="/admin" replace />
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setPending(true); setFailure('')
    try { await signIn(email.trim(), password) }
    catch (problem) { setFailure(problem instanceof Error ? problem.message : t('The request could not be completed.')) }
    finally { setPending(false) }
  }
  return <main className="admin-login">
    <section className="admin-login-brand">
      <div className="admin-brand-mark large"><Bot size={28} aria-hidden="true" /></div>
      <h1>{t('Administration')}</h1>
      <p>{t('Platform operations')}</p>
      <ul>
        <li><ShieldCheck size={16} />{t('Only a SuperAdmin can manage administrator accounts or platform settings.')}</li>
        <li><ShieldCheck size={16} />{t('All figures are read directly from PostgreSQL and recorded AI usage; no values are estimated.')}</li>
      </ul>
      <div className="admin-login-controls">
        <select value={language} aria-label={t('Language')} onChange={(event) => setLanguage(event.target.value as typeof language)}>
          {adminLanguages.map(({ code, name }) => <option key={code} value={code}>{name}</option>)}
        </select>
        <Button size="small" variant="ghost" onClick={() => setTheme(theme === 'dark' ? 'light' : 'dark')}>{theme === 'dark' ? t('Light') : t('Dark')}</Button>
      </div>
    </section>
    <section className="admin-login-form-wrap">
      <form className="admin-login-form" onSubmit={submit}>
        <div className="admin-login-heading"><h2>{t('Administration sign in')}</h2><p>{t('Use an account with the Administrator or SuperAdmin role.')}</p></div>
        {denied && <p className="admin-notice admin-notice-error" role="alert">{t('Your session does not have administrative access. Sign in with an administrator account.')}{' '}
          <button type="button" className="admin-link-button" onClick={() => void signOut()}>{t('Sign out')}</button></p>}
        {failure && <p className="admin-notice admin-notice-error" role="alert">{failure}</p>}
        {error && !failure && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
        <label className="admin-field"><span>{t('Email')}</span><input type="email" autoComplete="username" required value={email} onChange={(event) => setEmail(event.target.value)} /></label>
        <label className="admin-field"><span>{t('Password')}</span><input type="password" autoComplete="current-password" required value={password} onChange={(event) => setPassword(event.target.value)} /></label>
        <Button type="submit" variant="primary" disabled={pending}><LogIn size={16} />{pending ? t('Working…') : t('Sign in')}</Button>
        <Link className="admin-login-back" to="/">{t('Back to the student workspace')}</Link>
      </form>
    </section>
  </main>
}

function AdminUnavailable() {
  const t = useAdminT()
  return <main className="admin-route-state admin-unavailable">
    <div className="admin-brand-mark large"><Bot size={28} /></div>
    <h1>{t('The administration portal needs the real API.')}</h1>
    <p>{t('Set VITE_API_MODE=real and VITE_API_BASE_URL to connect it. The student demo remains available separately.')}</p>
    <Button asChild variant="primary"><Link to="/">{t('Back to the student workspace')}</Link></Button>
  </main>
}
