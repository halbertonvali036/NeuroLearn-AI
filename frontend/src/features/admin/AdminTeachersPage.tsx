import { Check, GraduationCap, RefreshCw, X } from 'lucide-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useAdminAuth } from './auth'
import { ProfileAvatar } from '../../components/Avatar'
import { Button, Modal } from '../../components/ui'
import { adminApi } from './api'
import { AdminEmpty, AdminPageHeader, AdminPanel, Badge, PageState, useDateFormat, useNumberFormat } from './components'
import { useAdminT } from './i18n'
import type { AdminTeacherApplication } from './types'

const statusTone: Record<string, string> = { Pending: 'amber', Approved: 'green', Rejected: 'red', Withdrawn: 'slate' }

export default function AdminTeachersPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const queryClient = useQueryClient()
  const [selected, setSelected] = useState<AdminTeacherApplication>()
  const isSuper = useAdminAuth((state) => state.account?.roles.includes('SuperAdmin') ?? false)
  const teachers = useQuery({ queryKey: ['admin', 'teachers'], queryFn: adminApi.teachers })
  const applications = useQuery({ queryKey: ['admin', 'teacher-applications'], queryFn: () => adminApi.teacherApplications(), enabled: isSuper })
  const pending = applications.data?.items.filter((item) => item.status === 'Pending') ?? []
  const reviewed = applications.data?.items.filter((item) => item.status !== 'Pending') ?? []
  const refresh = () => { void teachers.refetch(); if (isSuper) void applications.refetch() }

  const invalidate = async () => {
    await queryClient.invalidateQueries({ queryKey: ['admin', 'teacher-applications'] })
    await queryClient.invalidateQueries({ queryKey: ['admin', 'teachers'] })
    await queryClient.invalidateQueries({ queryKey: ['admin', 'users'] })
    await queryClient.invalidateQueries({ queryKey: ['admin', 'overview'] })
  }

  return <>
    <AdminPageHeader title={t('Teachers')} description={isSuper ? t('Review teacher applications and monitor every account holding the Teacher role.') : t('Only SuperAdmins can review teacher applications.')}
      actions={<Button size="small" onClick={refresh} disabled={teachers.isFetching || applications.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>} />

    {isSuper && <AdminPanel title={t('Teacher applications')} subtitle={t('Approving an application grants the Teacher role and revokes the applicant’s sessions. Rejecting never changes roles.')}>
      <PageState loading={applications.isLoading} error={applications.error} onRetry={() => void applications.refetch()}>
        {applications.data && <>
          {pending.length === 0
            ? <AdminEmpty title={t('No pending applications')} description={t('New teacher applications appear here for review.')} />
            : <div className="admin-table-wrap"><table className="admin-table">
              <thead><tr><th>{t('Applicant')}</th><th>{t('Institution')}</th><th>{t('Subject area')}</th><th>{t('Submitted')}</th><th aria-label={t('Actions')} /></tr></thead>
              <tbody>{pending.map((application) => <tr key={application.id}>
                <td><div className="admin-user-cell"><span className="admin-avatar small" aria-hidden="true">{application.fullName.slice(0, 1).toUpperCase() || '?'}</span><div><strong>{application.fullName}</strong><span>{application.email}</span></div></div></td>
                <td>{application.institution}</td>
                <td>{application.subjectArea}</td>
                <td className="admin-nowrap">{date(application.createdAt, false)}</td>
                <td><Button size="small" onClick={() => setSelected(application)}><GraduationCap size={15} />{t('Review')}</Button></td>
              </tr>)}</tbody>
            </table></div>}
          {reviewed.length > 0 && <div className="admin-table-wrap admin-section-gap">
            <table className="admin-table">
              <thead><tr><th>{t('Applicant')}</th><th>{t('Status')}</th><th>{t('Review note')}</th><th>{t('Reviewed')}</th><th>{t('Created')}</th></tr></thead>
              <tbody>{reviewed.map((application) => <tr key={application.id}>
                <td><div className="admin-user-cell"><span className="admin-avatar small" aria-hidden="true">{application.fullName.slice(0, 1).toUpperCase() || '?'}</span><div><strong>{application.fullName}</strong><span>{application.email}</span></div></div></td>
                <td><Badge tone={statusTone[application.status] ?? 'neutral'}>{t(application.status)}</Badge></td>
                <td>{application.reviewNote || '—'}</td>
                <td className="admin-nowrap">{application.reviewedByEmail ?? '—'}</td>
                <td className="admin-nowrap">{date(application.createdAt, false)}</td>
              </tr>)}</tbody>
            </table>
          </div>}
        </>}
      </PageState>
    </AdminPanel>}

    <AdminPanel title={t('Teachers')} subtitle={t('Classroom and assignment load for every account holding the Teacher role.')}>
      <PageState loading={teachers.isLoading} error={teachers.error} onRetry={() => void teachers.refetch()}>
        {teachers.data && (teachers.data.length === 0
          ? <AdminEmpty title={t('No teachers yet')} description={t('Teachers appear here after a SuperAdmin approves their application.')} />
          : <div className="admin-table-wrap">
            <table className="admin-table">
              <thead><tr><th>{t('Display name')}</th><th>{t('Status')}</th><th>{t('Plan')}</th><th>{t('Classrooms')}</th><th>{t('Members')}</th><th>{t('Assignments')}</th><th>{t('Created')}</th></tr></thead>
              <tbody>{teachers.data.map((teacher) => <tr key={teacher.id}>
                <td><div className="admin-user-cell"><ProfileAvatar className="admin-avatar small" userId={teacher.id} name={teacher.displayName || teacher.email} hasAvatar={teacher.hasAvatar} version={teacher.avatarVersion} fallback={<GraduationCap size={15} />} aria-hidden /><div><strong>{teacher.displayName || '—'}</strong><span>{teacher.email}</span></div></div></td>
                <td><Badge tone={teacher.suspended ? 'red' : 'green'}>{teacher.suspended ? t('Suspended') : t('Active')}</Badge></td>
                <td><Badge tone={teacher.plan === 'pro' ? 'violet' : 'neutral'}>{teacher.plan === 'pro' ? t('Pro') : t('Free')}</Badge></td>
                <td>{number(teacher.classrooms)}</td>
                <td>{number(teacher.students)}</td>
                <td>{number(teacher.assignments)}</td>
                <td className="admin-nowrap">{date(teacher.createdAt, false)}</td>
              </tr>)}</tbody>
            </table>
          </div>)}
      </PageState>
    </AdminPanel>

    {isSuper && <ReviewDialog application={selected} onClose={() => setSelected(undefined)} onDecided={() => void invalidate()} />}
  </>
}

function ReviewDialog({ application, onClose, onDecided }: {
  application?: AdminTeacherApplication; onClose: () => void; onDecided: () => void
}) {
  const t = useAdminT()
  const date = useDateFormat()
  const [note, setNote] = useState('')
  const [error, setError] = useState('')
  const approve = useMutation({
    mutationFn: () => adminApi.approveTeacherApplication(application!.id, note.trim()),
    onSuccess: () => { setNote(''); setError(''); onDecided(); onClose() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  const reject = useMutation({
    mutationFn: () => adminApi.rejectTeacherApplication(application!.id, note.trim()),
    onSuccess: () => { setNote(''); setError(''); onDecided(); onClose() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  const busy = approve.isPending || reject.isPending
  return <Modal open={!!application} onOpenChange={(open) => { if (!open && !busy) { setNote(''); setError(''); onClose() } }}
    title={t('Teacher application')} description={application?.email ?? ''} contentClassName="admin-dialog">
    {application && <>
      <dl className="admin-application-details">
        <div><dt>{t('Full name')}</dt><dd>{application.fullName}</dd></div>
        <div><dt>{t('Institution')}</dt><dd>{application.institution}</dd></div>
        <div><dt>{t('Subject area')}</dt><dd>{application.subjectArea}</dd></div>
        <div><dt>{t('Submitted')}</dt><dd>{date(application.createdAt)}</dd></div>
      </dl>
      <div className="admin-application-motivation"><strong>{t('Motivation')}</strong><p>{application.motivation}</p></div>
      <label className="admin-field-block">{t('Review note (optional)')}
        <textarea value={note} onChange={(event) => setNote(event.target.value)} rows={3} maxLength={500} placeholder={t('Shared with the applicant')} />
      </label>
      <p className="admin-notice">{t('Approval grants the Teacher role after the applicant signs in again. Both decisions are recorded in the audit log.')}</p>
      {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
      <div className="admin-dialog-actions">
        <Button size="small" variant="primary" disabled={busy} onClick={() => approve.mutate()}><Check size={15} />{approve.isPending ? t('Approving…') : t('Approve application')}</Button>
        <Button size="small" variant="danger" disabled={busy} onClick={() => reject.mutate()}><X size={15} />{reject.isPending ? t('Rejecting…') : t('Reject application')}</Button>
      </div>
    </>}
  </Modal>
}
