import { Suspense, useEffect, useLayoutEffect } from 'react'
import { Link, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { Button, ErrorState, Skeleton } from '../../components/ui'
import { backendMode } from '../../services/http'
import NotFoundPage from '../notfound/NotFoundPage'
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
import { useAdminPreferences } from './preferences'
import './admin.css'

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
  return <div className="admin-route-state"><Skeleton label="Loading" /></div>
}

function AdminGate() {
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

  if (session === 'loading') return <AdminLoading />
  if (session === 'signedIn') return <AdminSurface base={base} />
  if (session === 'error') return <main className="admin-route-state">
    <ErrorState message={error ?? 'This page could not be loaded.'} retry={() => void restore()} />
    <Button asChild variant="secondary"><Link to="/">Back to Home</Link></Button>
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
    document.body.classList.add('admin-body')
    return () => document.body.classList.remove('admin-body')
  }, [theme, language])
  return <AdminLayout base={base}>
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
  </AdminLayout>
}
