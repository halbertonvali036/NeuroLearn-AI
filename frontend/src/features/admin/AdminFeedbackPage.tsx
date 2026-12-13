import { MessageSquare, RefreshCw, Star } from 'lucide-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Button, Modal } from '../../components/ui'
import { adminApi } from './api'
import { AdminEmpty, AdminPageHeader, AdminPanel, Badge, Field, PageState, Pagination, statusTone, useDateFormat } from './components'
import { useAdminT } from './i18n'
import type { AdminFeedback, FeedbackStatus } from './types'

const statuses: FeedbackStatus[] = ['open', 'reviewed', 'resolved', 'dismissed']

export default function AdminFeedbackPage() {
  const t = useAdminT()
  const date = useDateFormat()
  const [status, setStatus] = useState('')
  const [offset, setOffset] = useState(0)
  const [selected, setSelected] = useState<AdminFeedback>()
  const list = useQuery({ queryKey: ['admin', 'feedback', status, offset], queryFn: () => adminApi.feedback({ status, offset, limit: 20 }) })
  return <>
    <AdminPageHeader title={t('Feedback')} description={t('Student and staff feedback submitted through the workspace. Triage updates are recorded in the administrative audit log.')}
      actions={<>
        <select value={status} aria-label={t('Filter')} onChange={(event) => { setStatus(event.target.value); setOffset(0) }}>
          <option value="">{t('All')} · {t('Status')}</option>
          {statuses.map((value) => <option key={value} value={value}>{t(value[0].toUpperCase() + value.slice(1))}</option>)}
        </select>
        <Button size="small" onClick={() => void list.refetch()} disabled={list.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>
      </>} />
    <PageState loading={list.isLoading} error={list.error} onRetry={() => void list.refetch()}>
      {list.data && <AdminPanel>
        <div className="admin-announcement-summary"><span><strong>{list.data.open}</strong> {t('Open').toLowerCase()}</span><span><strong>{list.data.resolved}</strong> {t('Resolved').toLowerCase()}</span><span><strong>{list.data.total}</strong> {t('All').toLowerCase()}</span></div>
        {list.data.items.length === 0 ? <AdminEmpty title={t('No feedback yet')} /> : <div className="admin-feedback-list">
          {list.data.items.map((item) => <button key={item.id} className="admin-feedback-row" onClick={() => setSelected(item)}>
            <span className="admin-icon-bubble"><MessageSquare size={17} /></span>
            <div className="admin-feedback-main"><div><strong>{item.subject}</strong><Badge tone={statusTone(item.status)}>{t(item.status[0].toUpperCase() + item.status.slice(1))}</Badge><Badge tone="blue">{t(item.category[0].toUpperCase() + item.category.slice(1))}</Badge></div>
              <p>{item.message}</p><span>{item.ownerEmail} · {date(item.createdAt)}</span></div>
            {item.rating && <span className="admin-rating" aria-label={`${t('Rating')}: ${item.rating}`}>{Array.from({ length: item.rating }, (_, index) => <Star key={index} size={13} fill="currentColor" />)}</span>}
          </button>)}
        </div>}
        <Pagination offset={offset} limit={20} total={list.data.total} onChange={setOffset} />
      </AdminPanel>}
    </PageState>
    <FeedbackDialog key={selected?.id ?? 'closed'} item={selected} onClose={() => setSelected(undefined)} />
  </>
}

function FeedbackDialog({ item, onClose }: { item?: AdminFeedback; onClose: () => void }) {
  const t = useAdminT()
  const date = useDateFormat()
  const queryClient = useQueryClient()
  const [status, setStatus] = useState<FeedbackStatus>(item?.status ?? 'open')
  const [note, setNote] = useState(item?.adminNote ?? '')
  const [error, setError] = useState('')
  const mutation = useMutation({
    mutationFn: () => adminApi.updateFeedback(item!.id, status, note.trim() || null),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['admin', 'feedback'] })
      await queryClient.invalidateQueries({ queryKey: ['admin', 'overview'] })
      await queryClient.invalidateQueries({ queryKey: ['admin', 'audit'] })
      onClose()
    },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  return <Modal open={!!item} onOpenChange={(open) => { if (!open) onClose() }} title={item?.subject ?? t('Feedback')} description={item ? `${item.ownerEmail} · ${date(item.createdAt)}` : ''} contentClassName="admin-dialog">
    {item && <>
      <div className="admin-badges"><Badge tone="blue">{t(item.category[0].toUpperCase() + item.category.slice(1))}</Badge>{item.rating && <Badge tone="amber">{t('Rating')}: {item.rating}/5</Badge>}</div>
      <p className="admin-feedback-message">{item.message}</p>
      <Field label={t('Status')}><select value={status} onChange={(event) => setStatus(event.target.value as FeedbackStatus)}>
        {statuses.map((value) => <option key={value} value={value}>{t(value[0].toUpperCase() + value.slice(1))}</option>)}
      </select></Field>
      <Field label={t('Internal note')}><textarea rows={4} maxLength={1000} value={note} onChange={(event) => setNote(event.target.value)} /></Field>
      {item.handledByEmail && <p className="admin-muted">{t('Reviewed')}: {item.handledByEmail} · {date(item.handledAt)}</p>}
      {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
      <div className="admin-dialog-actions"><Button onClick={onClose}>{t('Cancel')}</Button><Button variant="primary" onClick={() => mutation.mutate()} disabled={mutation.isPending}>{t('Update feedback')}</Button></div>
    </>}
  </Modal>
}
