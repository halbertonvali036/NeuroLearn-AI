import { lazy, Suspense, useEffect, useLayoutEffect } from 'react'
import { Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { Button, ErrorState, Skeleton } from '../../components/ui'
import { ConnectionStatus } from '../../components/ConnectionStatus'
import i18n from '../../app/i18n'
import { backendMode } from '../../services/http'
import AdminLayout from './AdminLayout'
import { useAdminAuth } from './auth'
import { useAdminT } from './i18n'
import { useAdminPreferences } from './preferences'
import './admin.css'

const NotFoundPage = lazy(() => import('../notfound/NotFoundPage'))
const AdminOverviewPage = lazy(() => import('./AdminOverviewPage'))
const AdminUsersPage = lazy(() => import('./AdminUsersPage'))
const AdminRolesPage = lazy(() => import('./AdminRolesPage'))
const AdminTeachersPage = lazy(() => import('./AdminTeachersPage'))
const AdminAiPage = lazy(() => import('./AdminAiPage'))
const AdminDocumentsPage = lazy(() => import('./AdminDocumentsPage'))
const AdminHealthPage = lazy(() => import('./AdminHealthPage'))
const AdminAuditPage = lazy(() => import('./AdminAuditPage'))
const AdminAnnouncementsPage = lazy(() => import('./AdminAnnouncementsPage'))
const AdminFeedbackPage = lazy(() => import('./AdminFeedbackPage'))
const AdminSettingsPage = lazy(() => import('./AdminSettingsPage'))

/**
 * There is no administration login page. The panel reuses the single
 * NeuroLearn session and shows the ordinary 404 page whenever the server
 * account does not carry an administrative role. The backend policy remains
 * the actual authorization boundary.
 */
export default function AdminApp() {
  if (!backendMode) return <NotFoundPage />
  return <Suspense fallback={<AdminLoading />}>
    <AdminGate />
  </Suspense>
}

function AdminLoading() {
  const t = useAdminT()
  return <div className="admin-route-state"><Skeleton label={t('Loading')} /></div>
}

function AdminGate() {
  const t = useAdminT()
  const location = useLocation()
  const session = useAdminAuth((state) => state.session)
  const error = useAdminAuth((state) => state.error)
  const restore = useAdminAuth((state) => state.restore)
  const base = location.pathname.startsWith('/app/admin') ? '/app/admin' : '/admin'

  useEffect(() => {
    // Always revalidate against the API on entry so an expired, revoked or
    // client-forged session never exposes the panel shell.
    void restore()
  }, [restore])

  if (session === 'loading') return <main className="admin-route-state"><ConnectionStatus label={t('Restoring the administration session')} translate={t} /></main>
  if (session === 'signedIn') return <AdminSurface base={base} />
  if (session === 'error') return <main className="admin-route-state">
    <ErrorState message={t(error ?? 'This page could not be loaded.')} retry={() => void restore()} retryLabel={t('Retry')} />
    <Button asChild variant="secondary"><Link to="/">{t('Back to Home')}</Link></Button>
  </main>
  return <NotFoundPage />
}

function AdminSurface({ base }: { base: string }) {
  const theme = useAdminPreferences((state) => state.theme)
  const language = useAdminPreferences((state) => state.language)
  useLayoutEffect(() => {
    const root = document.documentElement
    root.classList.toggle('dark', theme === 'dark')
    root.classList.remove('high-contrast', 'reduce-motion', 'reading-spacing', 'notfound-active')
    root.style.fontSize = '100%'
    root.lang = language
    void i18n.changeLanguage(language)
  }, [theme, language])
  return <AdminLayout base={base}>
    <AdminRoutes base={base} />
  </AdminLayout>
}

function AdminRoutes({ base }: { base: string }) {
  const t = useAdminT()
  return <Suspense fallback={<Skeleton label={t('Loading administration data')} />}>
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
      <Route path="*" element={<Navigate to={base} replace />} />
    </Routes>
  </Suspense>
}
