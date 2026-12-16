import { authorized } from '../../services/http'
import type {
  AdminAnnouncement, AdminAuditEntry, AdminContext, AdminDocuments, AdminFeedback, AdminHealth,
  AdminOverview, AdminRoles, AdminSetting, AdminTeacher, AdminTeacherApplication, AdminUserDetail, AdminUserPage, AdminAiUsage,
  AnnouncementAudience, FeedbackStatus, PageResult, PlanTierKey,
} from './types'

const qs = (values: Record<string, string | number | undefined>) => {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(values)) if (value !== undefined && value !== '') params.set(key, String(value))
  const text = params.toString()
  return text ? `?${text}` : ''
}

export const adminApi = {
  providerHealth: (days: number) => authorized<{ name: string; enabled: boolean; circuit: string; meanMs: number | null; rateLimited: number }[]>(`/admin/ai/providers?days=${days}`),
  context: () => authorized<AdminContext>('/admin/context'),
  overview: () => authorized<AdminOverview>('/admin/overview'),
  users: (params: { search?: string; role?: string; status?: string; offset?: number; limit?: number }) =>
    authorized<AdminUserPage>(`/admin/users${qs(params)}`),
  user: (id: string) => authorized<AdminUserDetail>(`/admin/users/${id}`),
  setRoles: (id: string, roles: string[]) => authorized<AdminUserDetail>(`/admin/users/${id}/roles`, 'PUT', { roles }),
  setStatus: (id: string, suspended: boolean) => authorized<AdminUserDetail>(`/admin/users/${id}/status`, 'PATCH', { suspended }),
  revokeSessions: (id: string) => authorized<void>(`/admin/users/${id}/sessions/revoke`, 'POST'),
  deleteUser: (id: string) => authorized<void>(`/admin/users/${id}`, 'DELETE'),
  roles: () => authorized<AdminRoles>('/admin/roles'),
  teachers: () => authorized<AdminTeacher[]>('/admin/teachers'),
  teacherApplications: (status?: string) =>
    authorized<{ items: AdminTeacherApplication[] }>(`/admin/teacher-applications${qs({ status })}`),
  approveTeacherApplication: (id: string, note: string) =>
    authorized<AdminTeacherApplication>(`/admin/teacher-applications/${id}/approve`, 'POST', { note }),
  rejectTeacherApplication: (id: string, note: string) =>
    authorized<AdminTeacherApplication>(`/admin/teacher-applications/${id}/reject`, 'POST', { note }),
  setPlan: (id: string, plan: PlanTierKey) =>
    authorized<{ plan: PlanTierKey }>(`/admin/users/${id}/plan`, 'POST', { plan }),
  aiUsage: (days: number) => authorized<AdminAiUsage>(`/admin/ai/usage?days=${days}`),
  documents: () => authorized<AdminDocuments>('/admin/documents'),
  health: () => authorized<AdminHealth>('/admin/health'),
  audit: (params: { action?: string; targetType?: string; targetId?: string; offset?: number; limit?: number }) =>
    authorized<PageResult<AdminAuditEntry>>(`/admin/audit${qs(params)}`),
  announcements: (offset = 0, limit = 25) =>
    authorized<{ items: AdminAnnouncement[]; total: number; offset: number; limit: number; published: number; drafts: number }>(
      `/admin/announcements${qs({ offset, limit })}`),
  createAnnouncement: (input: { title: string; body: string; audience: AnnouncementAudience }) =>
    authorized<AdminAnnouncement>('/admin/announcements', 'POST', input),
  updateAnnouncement: (id: string, input: { title: string; body: string; audience: AnnouncementAudience }) =>
    authorized<AdminAnnouncement>(`/admin/announcements/${id}`, 'PUT', input),
  publishAnnouncement: (id: string) => authorized<AdminAnnouncement>(`/admin/announcements/${id}/publish`, 'POST'),
  archiveAnnouncement: (id: string) => authorized<AdminAnnouncement>(`/admin/announcements/${id}/archive`, 'POST'),
  deleteAnnouncement: (id: string) => authorized<void>(`/admin/announcements/${id}`, 'DELETE'),
  feedback: (params: { status?: string; offset?: number; limit?: number }) =>
    authorized<{ items: AdminFeedback[]; total: number; offset: number; limit: number; open: number; resolved: number }>(
      `/admin/feedback${qs(params)}`),
  updateFeedback: (id: string, status: FeedbackStatus, adminNote: string | null) =>
    authorized<AdminFeedback>(`/admin/feedback/${id}`, 'PATCH', { status, adminNote }),
  settings: () => authorized<AdminSetting[]>('/admin/settings'),
  updateSettings: (values: Record<string, string>) => authorized<AdminSetting[]>('/admin/settings', 'PUT', { values }),
}

export type { AnnouncementAudience, FeedbackStatus }
