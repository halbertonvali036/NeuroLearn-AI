import { QueryClientProvider } from '@tanstack/react-query'
import { MotionConfig } from 'framer-motion'
import { CheckCircle2, X } from 'lucide-react'
import { Component, lazy, StrictMode, Suspense, useEffect, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import i18n from './app/i18n'
import { queryClient } from './app/query'
import Shell from './app/Shell'
import { useApp } from './app/store'
import { Button, ErrorState, Skeleton } from './components/ui'
import LandingPage from './features/landing/LandingPage'
import { backendMode } from './services/http'
import './styles.css'

const OverviewPage = lazy(() => import('./features/overview/OverviewPage'))
const AuthPage = lazy(() => import('./features/auth/AuthPage'))
const RealAuthPage = lazy(() => import('./features/auth/RealAuthPage'))
const SubjectsPage = lazy(() => import('./features/subjects/SubjectsPage'))
const DocumentsPage = lazy(() => import('./features/documents/DocumentsPage'))
const RealDocumentsPage = lazy(() => import('./features/documents/RealDocumentsPage'))
const TutorPage = lazy(() => import('./features/tutor/TutorPage'))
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

function WorkspaceGate() {
  const { session, sessionError, restore } = useApp()
  useEffect(() => {
    if (backendMode && useApp.getState().session === 'loading') void restore()
  }, [restore])
  if (!backendMode || session === 'signedIn') return <Shell />
  if (session === 'signedOut') return <Navigate to="/auth/login" replace />
  return <div className="route-loading">{session === 'error'
    ? <><ErrorState message={sessionError ?? 'Unable to open your workspace.'} retry={() => void restore()} /><Button asChild><Link to="/auth/login">Sign in</Link></Button></>
    : <Skeleton label="Restoring your workspace" />}</div>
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
    return this.state.failed ? <div className="route-error"><ErrorState message="This page couldn’t open. Retry or return to the overview." retry={() => window.location.reload()} /><Button asChild><Link to="/app">Back to overview</Link></Button></div> : this.props.children
  }
}
function App() {
  const location = useLocation()
  const preferences = useApp((state) => state.workspace.preferences)
  const notice = useApp((state) => state.notice)
  const dismiss = useApp((state) => state.dismiss)
  useEffect(() => {
    const root = document.documentElement
    root.classList.toggle('dark', preferences.theme === 'dark')
    root.classList.toggle('high-contrast', preferences.contrast)
    root.classList.toggle('reduce-motion', preferences.motion)
    root.classList.toggle('reading-spacing', preferences.spacing)
    root.style.fontSize = `${preferences.font}%`
    root.lang = preferences.language
    void i18n.changeLanguage(preferences.language)
  }, [preferences])
  useEffect(() => { window.scrollTo(0, 0) }, [location.pathname])
  useEffect(() => {
    if (!notice) return
    const timeout = window.setTimeout(dismiss, notice.kind === 'error' ? 8500 : 4500)
    return () => window.clearTimeout(timeout)
  }, [notice, dismiss])
  return <MotionConfig reducedMotion={preferences.motion ? 'always' : 'user'}>
    <PageBoundary route={location.pathname}><Suspense fallback={<div className="route-loading"><Skeleton label="Loading workspace page" /></div>}>
      <Routes>
        <Route path="/" element={<LandingPage />} />
        <Route path="/auth/:page" element={backendMode ? <RealAuthPage key={location.pathname} /> : <AuthPage key={location.pathname} />} />
        <Route path="/app" element={<WorkspaceGate />}>
          <Route index element={<OverviewPage />} />
          <Route path="subjects" element={<SubjectsPage />} />
          <Route path="documents" element={backendMode ? <RealDocumentsPage /> : <DocumentsPage />} />
          <Route path="tutor" element={backendMode ? <ApiUnavailable title="AI Tutor" detail="No inference provider is configured for real workspaces." /> : <TutorPage />} />
          <Route path="exams" element={<AssessmentPage />} />
          <Route path="map" element={<KnowledgePage />} />
          <Route path="planner" element={<PlannerPage key={location.search} />} />
          <Route path="flashcards" element={<FlashcardsPage />} />
          <Route path="focus" element={backendMode ? <RealFocusPage /> : <FocusPage />} />
          <Route path="analytics" element={<AnalyticsPage />} />
          <Route path="accessibility" element={<AccessibilityPage />} />
          <Route path="teacher" element={backendMode ? <ApiUnavailable title="Teacher Portal" detail="Classrooms and assessment assignments are available through the API. The real-mode teacher interface is not connected yet." /> : <TeacherPage />} />
          <Route path="settings" element={<SettingsPage />} />
        </Route>
        <Route path="*" element={<main className="route-error"><h1>Page not found</h1><Button asChild variant="primary"><Link to="/app">Open the workspace</Link></Button></main>} />
      </Routes>
    </Suspense></PageBoundary>
    {notice && <div className="toast" role={notice.kind === 'error' ? 'alert' : 'status'}><CheckCircle2 size={18} /><span>{notice.message}</span><Button variant="ghost" size="icon" aria-label="Dismiss notification" onClick={dismiss}><X size={16} /></Button></div>}
  </MotionConfig>
}

createRoot(document.getElementById('root')!).render(<StrictMode><QueryClientProvider client={queryClient}><BrowserRouter><App /></BrowserRouter></QueryClientProvider></StrictMode>)
