import { QueryClientProvider } from '@tanstack/react-query'
import { CheckCircle2, X } from 'lucide-react'
import { Component, lazy, StrictMode, Suspense, useEffect, useLayoutEffect, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import i18n from './app/i18n'
import { queryClient } from './app/query'
import { useApp } from './app/store'
import { usePublicAppearance } from './app/preferences'
import { Button, ErrorState, Skeleton } from './components/ui'
import { ConnectionStatus } from './components/ConnectionStatus'
import LandingPage from './features/landing/LandingPage'
import { backendMode } from './services/http'
import { isAdministrativePath } from './services/roles'
import '@fontsource-variable/inter'
import './styles.css'
import './phase5.css'

const Shell = lazy(() => import('./app/Shell'))
const OverviewPage = lazy(() => import('./features/overview/OverviewPage'))
const AuthPage = lazy(() => import('./features/auth/AuthPage'))
const RealAuthPage = lazy(() => import('./features/auth/RealAuthPage'))
const AuthLayout = lazy(() => import('./features/auth/AuthLayout'))
const SubjectsPage = lazy(() => import('./features/subjects/SubjectsPage'))
const DocumentsPage = lazy(() => import('./features/documents/DocumentsPage'))
const RealDocumentsPage = lazy(() => import('./features/documents/RealDocumentsPage'))
const TutorPage = lazy(() => import('./features/tutor/TutorPage'))
const RealTutorPage = lazy(() => import('./features/tutor/RealTutorPage'))
const AssessmentPage = lazy(() => import('./features/assessment/AssessmentPage'))
const KnowledgePage = lazy(() => import('./features/knowledge/KnowledgePage'))
const PlannerPage = lazy(() => import('./features/planner/PlannerPage'))
const FlashcardsPage = lazy(() => import('./features/flashcards/FlashcardsPage'))
const FocusPage = lazy(() => import('./features/focus/FocusPage'))
const RealFocusPage = lazy(() => import('./features/focus/RealFocusPage'))
const AnalyticsPage = lazy(() => import('./features/analytics/AnalyticsPage'))
const TeacherPage = lazy(() => import('./features/teacher/TeacherPage'))
const AccessibilityPage = lazy(() => import('./features/preferences/PreferencesPages').then((module) => ({ default: module.AccessibilityPage })))
const SettingsPage = lazy(() => import('./features/preferences/PreferencesPages').then((module) => ({ default: module.SettingsPage })))
const AdminApp = lazy(() => import('./features/admin/AdminApp'))
const NotFoundPage = lazy(() => import('./features/notfound/NotFoundPage'))

function WorkspaceGate() {
  const { t } = useTranslation()
  const session = useApp((state) => state.session)
  const sessionError = useApp((state) => state.sessionError)
  const restore = useApp((state) => state.restore)
  useEffect(() => {
    if (backendMode && useApp.getState().session === 'loading') void restore()
  }, [restore])
  if (!backendMode || session === 'signedIn') return <Shell />
  if (session === 'signedOut') return <Navigate to="/auth/login" replace />
  return <div className="route-loading">{session === 'error'
    ? <><ErrorState message={t(sessionError ?? 'Unable to open your workspace.')} retry={() => void restore()} /><Button asChild><Link to="/auth/login">{t('Sign in')}</Link></Button></>
    : <ConnectionStatus label={t('Restoring your workspace')} />}</div>
}

function ApiUnavailable({ title, detail }: { title: string; detail: string }) {
  return <div className="panel"><h1>{title}</h1><p className="muted">{detail}</p></div>
}

class PageBoundary extends Component<{ children: ReactNode; route: string }, { failed: boolean }> {
  state = { failed: false }
  static getDerivedStateFromError() { return { failed: true } }
  componentDidUpdate(previous: Readonly<{ route: string }>) {
    if (previous.route !== this.props.route && this.state.failed) this.setState({ failed: false })
  }
  render() {
    return this.state.failed ? <div className="route-error"><ErrorState message={i18n.t('This page couldn’t open. Retry or return to the overview.')} retry={() => window.location.reload()} /><Button asChild><Link to="/app">{i18n.t('Back to overview')}</Link></Button></div> : this.props.children
  }
}
function App() {
  const { t } = useTranslation()
  const location = useLocation()
  const workspacePreferences = useApp((state) => state.workspace.preferences)
  const publicAppearance = usePublicAppearance((state) => state.preferences)
  const adminRoute = isAdministrativePath(location.pathname)
  const publicRoute = !location.pathname.startsWith('/app')
  const preferences = backendMode && publicRoute ? publicAppearance : workspacePreferences
  const notice = useApp((state) => state.notice)
  const dismiss = useApp((state) => state.dismiss)
  useLayoutEffect(() => {
    // The administration portal applies its own persisted appearance; leaving this effect
    // untouched would let the student preference overwrite it on every navigation.
    if (adminRoute) return
    const root = document.documentElement
    const systemPrefersDark = () => window.matchMedia('(prefers-color-scheme: dark)').matches
    root.classList.toggle('dark', preferences.theme === 'dark' || (preferences.theme === 'system' && systemPrefersDark()))
    root.classList.toggle('high-contrast', 'contrast' in preferences && preferences.contrast === true)
    root.classList.toggle('reduce-motion', preferences.motion)
    root.classList.toggle('reading-spacing', 'spacing' in preferences && preferences.spacing === true)
    root.style.fontSize = `${'font' in preferences ? preferences.font : 100}%`
    root.lang = preferences.language
    void i18n.changeLanguage(preferences.language)
  }, [preferences, adminRoute])
  useEffect(() => {
    if (adminRoute || preferences.theme !== 'system') return
    const query = window.matchMedia('(prefers-color-scheme: dark)')
    const sync = () => document.documentElement.classList.toggle('dark', query.matches)
    query.addEventListener('change', sync)
    return () => query.removeEventListener('change', sync)
  }, [adminRoute, preferences.theme])
  useEffect(() => { window.scrollTo(0, 0) }, [location.pathname])
  useEffect(() => {
    if (!notice) return
    const timeout = window.setTimeout(dismiss, notice.kind === 'error' ? 8500 : 4500)
    return () => window.clearTimeout(timeout)
  }, [notice, dismiss])
  return <>
    <PageBoundary route={location.pathname}><Suspense fallback={<div className="route-loading"><Skeleton label={t('Loading workspace page')} /></div>}>
      <Routes>
        <Route path="/" element={<LandingPage />} />
        <Route path="/auth/:page" element={<AuthLayout>{backendMode
          ? <RealAuthPage key={location.key} /> : <AuthPage key={location.key} />}</AuthLayout>} />
        <Route path="/app/admin/*" element={<AdminApp />} />
        <Route path="/app" element={<WorkspaceGate />}>
          <Route index element={<OverviewPage />} />
          <Route path="subjects" element={<SubjectsPage />} />
          <Route path="documents" element={backendMode ? <RealDocumentsPage /> : <DocumentsPage />} />
          <Route path="tutor" element={backendMode ? <RealTutorPage /> : <TutorPage />} />
          <Route path="exams" element={<AssessmentPage />} />
          <Route path="map" element={<KnowledgePage />} />
          <Route path="planner" element={<PlannerPage key={location.search} />} />
          <Route path="flashcards" element={<FlashcardsPage />} />
          <Route path="focus" element={backendMode ? <RealFocusPage /> : <FocusPage />} />
          <Route path="analytics" element={<AnalyticsPage />} />
          <Route path="accessibility" element={<AccessibilityPage />} />
          <Route path="teacher" element={backendMode ? <ApiUnavailable title={t('Teacher Portal')} detail={t('The teacher workspace isn’t available in this build.')} /> : <TeacherPage />} />
          <Route path="settings" element={<SettingsPage />} />
        </Route>
        <Route path="/admin/*" element={<AdminApp />} />
        <Route path="*" element={<NotFoundPage />} />
      </Routes>
    </Suspense></PageBoundary>
    {notice && <div className="toast" role={notice.kind === 'error' ? 'alert' : 'status'}><CheckCircle2 size={18} /><span>{notice.message}</span><Button variant="ghost" size="icon" aria-label={t('Dismiss notification')} onClick={dismiss}><X size={16} /></Button></div>}
  </>
}

createRoot(document.getElementById('root')!).render(<StrictMode><QueryClientProvider client={queryClient}><BrowserRouter><App /></BrowserRouter></QueryClientProvider></StrictMode>)
