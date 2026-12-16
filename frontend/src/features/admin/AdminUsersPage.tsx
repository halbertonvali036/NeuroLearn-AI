import { BadgeCheck, Eye, RefreshCcw, Search, ShieldAlert, Sparkles, Trash2, UserRoundCog, UserX } from 'lucide-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { ProfileAvatar } from '../../components/Avatar'
import { Button, Modal } from '../../components/ui'
import { adminApi } from './api'
import { useAdminAuth } from './auth'
import { AdminPageHeader, AdminPanel, Badge, PageState, Pagination, roleTone, useDateFormat, useNumberFormat } from './components'
import { useAdminT } from './i18n'
import type { AdminUser } from './types'

export default function AdminUsersPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const queryClient = useQueryClient()
  const myRoles = useAdminAuth((state) => state.account?.roles ?? [])
  const isSuper = myRoles.includes('SuperAdmin')
  const [search, setSearch] = useState('')
  const [query, setQuery] = useState('')
  const [role, setRole] = useState('')
  const [status, setStatus] = useState('')
  const [offset, setOffset] = useState(0)
  const limit = 20
  const [selected, setSelected] = useState<AdminUser>()
  useEffect(() => {
    const timeout = window.setTimeout(() => { setQuery(search.trim()); setOffset(0) }, 350)
    return () => window.clearTimeout(timeout)
  }, [search])

  const users = useQuery({
    queryKey: ['admin', 'users', query, role, status, offset],
    queryFn: () => adminApi.users({ search: query, role, status, offset, limit }),
  })

  return <>
    <AdminPageHeader title={t('Users')} description={t('Search accounts, inspect their activity and apply role or access changes.')} />
    <AdminPanel>
      <div className="admin-toolbar">
        <label className="admin-search"><Search size={16} aria-hidden="true" /><input value={search} onChange={(event) => setSearch(event.target.value)} placeholder={t('Search by email or name')} aria-label={t('Search')} /></label>
        <select value={role} aria-label={t('Role')} onChange={(event) => { setRole(event.target.value); setOffset(0) }}>
          <option value="">{t('All')} · {t('Roles')}</option>
          {['Student', 'Teacher', 'Administrator', 'SuperAdmin'].map((value) => <option key={value} value={value}>{t(value)}</option>)}
        </select>
        <select value={status} aria-label={t('Status')} onChange={(event) => { setStatus(event.target.value); setOffset(0) }}>
          <option value="">{t('All')} · {t('Status')}</option>
          <option value="active">{t('Active')}</option>
          <option value="suspended">{t('Suspended')}</option>
        </select>
        <Button size="small" onClick={() => void users.refetch()} disabled={users.isFetching}><RefreshCcw size={15} className={users.isFetching ? 'admin-spin' : undefined} />{t('Refresh')}</Button>
      </div>
      <PageState loading={users.isLoading} error={users.error} onRetry={() => void users.refetch()}>
        {users.data && <div className="admin-table-wrap">
          <table className="admin-table">
            <thead><tr>
              <th>{t('Display name')}</th><th>{t('Roles')}</th><th>{t('Plan')}</th><th>{t('Status')}</th><th>{t('Last sign-in')}</th><th>{t('Documents')}</th><th>{t('Created')}</th><th aria-label={t('Actions')} />
            </tr></thead>
            <tbody>
              {users.data.items.map((user) => <tr key={user.id}>
                <td><div className="admin-user-cell"><ProfileAvatar className="admin-avatar small" userId={user.id} name={user.displayName || user.email} hasAvatar={user.hasAvatar} version={user.avatarVersion} aria-hidden /><div><strong>{user.displayName || '—'}</strong><span>{user.email}</span></div></div></td>
                <td><div className="admin-badges">{user.roles.map((value) => <Badge key={value} tone={roleTone(value)}>{t(value)}</Badge>)}</div></td>
                <td><Badge tone={user.plan === 'pro' ? 'violet' : 'neutral'}>{user.plan === 'pro' ? t('Pro') : t('Free')}</Badge></td>
                <td><Badge tone={user.suspended ? 'red' : 'green'}>{user.suspended ? t('Suspended') : t('Active')}</Badge></td>
                <td className="admin-nowrap">{date(user.lastLoginAt)}</td>
                <td>{number(user.documents)}</td>
                <td className="admin-nowrap">{date(user.createdAt, false)}</td>
                <td><Button size="small" onClick={() => setSelected(user)}><Eye size={15} />{t('Manage account')}</Button></td>
              </tr>)}
              {users.data.items.length === 0 && <tr><td colSpan={8}><div className="admin-empty-cell">{t('No records match these filters.')}</div></td></tr>}
            </tbody>
          </table>
          <div className="admin-table-summary">
            <span>{number(users.data.facets.students)} {t('Students')} · {number(users.data.facets.teachers)} {t('Teachers')} · {number(users.data.facets.administrators)} {t('Administrators')} · {number(users.data.facets.suspended)} {t('Suspended')}</span>
          </div>
          <Pagination offset={users.data.offset} limit={users.data.limit} total={users.data.total} onChange={setOffset} />
        </div>}
      </PageState>
    </AdminPanel>
    <UserDialog user={selected} onClose={() => setSelected(undefined)} isSuper={isSuper}
      onChanged={() => { void queryClient.invalidateQueries({ queryKey: ['admin', 'users'] }) }} />
  </>
}

function UserDialog({ user, onClose, isSuper, onChanged }: {
  user?: AdminUser; onClose: () => void; isSuper: boolean; onChanged: () => void
}) {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const queryClient = useQueryClient()
  const [roles, setRoles] = useState<string[]>([])
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const detail = useQuery({
    queryKey: ['admin', 'user', user?.id], queryFn: () => adminApi.user(user!.id), enabled: !!user,
  })
  useEffect(() => {
    if (detail.data) setRoles(detail.data.user.roles)
  }, [detail.data])
  useEffect(() => { setMessage(''); setError('') }, [user?.id])

  const invalidate = async () => {
    await queryClient.invalidateQueries({ queryKey: ['admin', 'user', user?.id] })
    await queryClient.invalidateQueries({ queryKey: ['admin', 'users'] })
    await queryClient.invalidateQueries({ queryKey: ['admin', 'overview'] })
    onChanged()
  }
  const saveRoles = useMutation({
    mutationFn: () => adminApi.setRoles(user!.id, roles),
    onSuccess: async () => { setMessage(t('Roles saved. The account must sign in again because sessions were revoked.')); setError(''); await invalidate() },
    onError: (failure) => { setMessage(''); setError(failure instanceof Error ? failure.message : t('The request could not be completed.')) },
  })
  const status = useMutation({
    mutationFn: (suspended: boolean) => adminApi.setStatus(user!.id, suspended),
    onSuccess: async () => { setMessage(t('Account status updated.')); setError(''); await invalidate() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  const revoke = useMutation({
    mutationFn: () => adminApi.revokeSessions(user!.id),
    onSuccess: async () => { setMessage(t('All active sessions were revoked.')); setError(''); await invalidate() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  const remove = useMutation({
    mutationFn: () => adminApi.deleteUser(user!.id),
    onSuccess: async () => { await invalidate(); onClose() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  const setPlan = useMutation({
    mutationFn: (plan: 'free' | 'pro') => adminApi.setPlan(user!.id, plan),
    onSuccess: async () => { setMessage(t('Plan updated. Pro is an illustrative preview tier; no payment is collected.')); setError(''); await invalidate() },
    onError: (failure) => { setMessage(''); setError(failure instanceof Error ? failure.message : t('The request could not be completed.')) },
  })

  const targetIsAdmin = (detail.data?.user.roles ?? user?.roles ?? []).some((value) => value === 'Administrator' || value === 'SuperAdmin')
  const canManage = isSuper || !targetIsAdmin
  const busy = saveRoles.isPending || status.isPending || revoke.isPending || remove.isPending || setPlan.isPending
  const currentPlan = detail.data?.user.plan ?? user?.plan ?? 'free'

  return <Modal open={!!user} onOpenChange={(open) => { if (!open) onClose() }} title={t('Account detail')} description={user?.email ?? ''} contentClassName="admin-dialog">
    <PageState loading={detail.isLoading} error={detail.error} onRetry={() => void detail.refetch()}>
      {detail.data && <>
        <div className="admin-detail-grid">
          <div><span>{t('Subjects')}</span><strong>{number(detail.data.subjects)}</strong></div>
          <div><span>{t('Concepts')}</span><strong>{number(detail.data.concepts)}</strong></div>
          <div><span>{t('Conversations')}</span><strong>{number(detail.data.conversations)}</strong></div>
          <div><span>{t('Decks')}</span><strong>{number(detail.data.decks)}</strong></div>
          <div><span>{t('Feedback submitted')}</span><strong>{number(detail.data.feedbackSubmitted)}</strong></div>
          <div><span>{t('Last sign-in')}</span><strong className="admin-small-strong">{date(detail.data.user.lastLoginAt)}</strong></div>
        </div>

        {!canManage && <p className="admin-notice"><ShieldAlert size={16} />{t('Only a SuperAdmin can manage administrator accounts or platform settings.')}</p>}
        {message && <p className="admin-notice admin-notice-success" role="status">{message}</p>}
        {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}

        <AdminPanel title={t('Roles for this account')}>
          <div className="admin-role-picker">
            {['Student', 'Teacher', 'Administrator', 'SuperAdmin'].map((value) => {
              const blocked = value === 'Teacher' ? !isSuper || !detail.data?.user.roles.includes('Teacher')
                : !isSuper && (value === 'Administrator' || value === 'SuperAdmin')
              return <label key={value} className={blocked ? 'disabled' : undefined}>
                <input type="checkbox" checked={roles.includes(value)} disabled={!canManage || blocked}
                  onChange={(event) => setRoles((current) => event.target.checked ? [...current, value] : current.filter((item) => item !== value))} />
                <Badge tone={roleTone(value)}>{t(value)}</Badge>
              </label>
            })}
          </div>
          <p className="muted">{t('Only a SuperAdmin can grant Teacher access by approving an application on the Teachers page.')}</p>
          <div className="admin-dialog-actions">
            <Button size="small" variant="primary" disabled={!canManage || busy || roles.length === 0} onClick={() => saveRoles.mutate()}><UserRoundCog size={15} />{t('Save roles')}</Button>
            <Button size="small" disabled={!canManage || busy} onClick={() => status.mutate(!detail.data.user.suspended)}>{detail.data.user.suspended ? <>{t('Activate account')}</> : <><UserX size={15} />{t('Suspend account')}</>}</Button>
            <Button size="small" disabled={!canManage || busy} onClick={() => revoke.mutate()}><RefreshCcw size={15} />{t('Revoke sessions')}</Button>
            {isSuper && <Button size="small" variant="danger" disabled={busy} onClick={() => {
              if (window.confirm(`${t('Delete account')} ${detail.data.user.email}?`)) remove.mutate()
            }}><Trash2 size={15} />{t('Delete account')}</Button>}
          </div>
        </AdminPanel>

        <AdminPanel title={t('Plan')} subtitle={t('No payments are processed. Only a SuperAdmin can assign the illustrative Pro tier; no card is requested.')}>
          <p className="admin-muted">{t('Current plan')}: <Badge tone={currentPlan === 'pro' ? 'violet' : 'neutral'}>{currentPlan === 'pro' ? t('Pro') : t('Free')}</Badge></p>
          {isSuper ? <div className="admin-dialog-actions">
            <Button size="small" variant={currentPlan === 'free' ? 'primary' : undefined} disabled={busy || currentPlan === 'free'} onClick={() => setPlan.mutate('free')}><BadgeCheck size={15} />{t('Set Free plan')}</Button>
            <Button size="small" variant={currentPlan === 'pro' ? 'primary' : undefined} disabled={busy || currentPlan === 'pro'} onClick={() => setPlan.mutate('pro')}><Sparkles size={15} />{t('Set Pro plan')}</Button>
          </div> : <p className="admin-muted">{t('Only a SuperAdmin can change a plan tier.')}</p>}
        </AdminPanel>

        <AdminPanel title={t('Recent activity')}>
          {detail.data.recentActivity.length === 0 ? <p className="admin-muted">{t('No data yet')}</p> : <ul className="admin-activity">
            {detail.data.recentActivity.map((event, index) => <li key={`${event.at}-${index}`}><span>{event.action}</span><time>{date(event.at)}</time></li>)}
          </ul>}
        </AdminPanel>
      </>}
    </PageState>
  </Modal>
}
