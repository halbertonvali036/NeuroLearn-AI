import { Archive, Megaphone, Pencil, Plus, RefreshCw, Send, Trash2 } from 'lucide-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Button, Modal } from '../../components/ui'
import { adminApi } from './api'
import { AdminEmpty, AdminPageHeader, AdminPanel, Badge, Field, PageState, Pagination, statusTone, useDateFormat } from './components'
import { useAdminT } from './i18n'
import type { AdminAnnouncement, AnnouncementAudience } from './types'

const audiences: { value: AnnouncementAudience; label: string }[] = [
  { value: 'all', label: 'Everyone' }, { value: 'students', label: 'Students only' },
  { value: 'teachers', label: 'Teachers only' }, { value: 'administrators', label: 'Administrators only' },
]

export default function AdminAnnouncementsPage() {
  const t = useAdminT()
  const date = useDateFormat()
  const queryClient = useQueryClient()
  const [offset, setOffset] = useState(0)
  const [editing, setEditing] = useState<AdminAnnouncement | 'new'>()
  const [error, setError] = useState('')
  const list = useQuery({ queryKey: ['admin', 'announcements', offset], queryFn: () => adminApi.announcements(offset, 20) })
  const refresh = async () => {
    await queryClient.invalidateQueries({ queryKey: ['admin', 'announcements'] })
    await queryClient.invalidateQueries({ queryKey: ['admin', 'overview'] })
  }
  const mutation = useMutation({
    mutationFn: async (input: { action: 'publish' | 'archive' | 'delete'; id: string }) => {
      if (input.action === 'publish') return adminApi.publishAnnouncement(input.id)
      if (input.action === 'archive') return adminApi.archiveAnnouncement(input.id)
      return adminApi.deleteAnnouncement(input.id)
    },
    onSuccess: async () => { setError(''); await refresh() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  return <>
    <AdminPageHeader title={t('Announcements')} description={t('Publishing sends a notification to every recipient in the selected audience. Published notices cannot be edited.')}
      actions={<>
        <Button size="small" onClick={() => void list.refetch()} disabled={list.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>
        <Button size="small" variant="primary" onClick={() => setEditing('new')}><Plus size={15} />{t('New announcement')}</Button>
      </>} />
    {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
    <PageState loading={list.isLoading} error={list.error} onRetry={() => void list.refetch()}>
      {list.data && (list.data.items.length === 0
        ? <AdminPanel><AdminEmpty title={t('No announcements yet')} action={<Button variant="primary" size="small" onClick={() => setEditing('new')}><Plus size={15} />{t('New announcement')}</Button>} /></AdminPanel>
        : <div className="admin-stack">
          <div className="admin-announcement-summary">
            <span><strong>{list.data.total}</strong> {t('Announcements').toLowerCase()}</span>
            <span><strong>{list.data.published}</strong> {t('Published').toLowerCase()}</span>
            <span><strong>{list.data.drafts}</strong> {t('Draft').toLowerCase()}</span>
          </div>
          {list.data.items.map((item) => <AdminPanel key={item.id} className="admin-announcement">
            <div className="admin-announcement-head">
              <div className="admin-announcement-title"><span className="admin-icon-bubble"><Megaphone size={18} /></span><div><h2>{item.title}</h2><span>{item.createdByEmail} · {date(item.createdAt)}</span></div></div>
              <div className="admin-badges">
                <Badge tone={statusTone(item.status)}>{t(item.status === 'draft' ? 'Draft' : item.status === 'published' ? 'Published' : 'Archived')}</Badge>
                <Badge tone="blue">{t(audiences.find((audience) => audience.value === item.audience)?.label || 'Everyone')}</Badge>
              </div>
            </div>
            <p className="admin-announcement-body">{item.body}</p>
            <div className="admin-announcement-actions">
              {item.status === 'draft' && <>
                <Button size="small" onClick={() => setEditing(item)}><Pencil size={15} />{t('Edit')}</Button>
                <Button size="small" variant="primary" onClick={() => mutation.mutate({ action: 'publish', id: item.id })} disabled={mutation.isPending}><Send size={15} />{t('Publish')}</Button>
              </>}
              {item.status === 'published' && <Button size="small" onClick={() => mutation.mutate({ action: 'archive', id: item.id })} disabled={mutation.isPending}><Archive size={15} />{t('Archive')}</Button>}
              <Button size="small" variant="danger" onClick={() => { if (window.confirm(`${t('Delete')} "${item.title}"?`)) mutation.mutate({ action: 'delete', id: item.id }) }} disabled={mutation.isPending}><Trash2 size={15} />{t('Delete')}</Button>
              {item.publishedAt && <span className="admin-muted">{t('Published')}: {date(item.publishedAt)}</span>}
            </div>
          </AdminPanel>)}
          <Pagination offset={list.data.offset} limit={list.data.limit} total={list.data.total} onChange={setOffset} />
        </div>)}
    </PageState>
    <AnnouncementDialog item={editing} onClose={() => setEditing(undefined)} onSaved={refresh} />
  </>
}

function AnnouncementDialog({ item, onClose, onSaved }: { item?: AdminAnnouncement | 'new'; onClose: () => void; onSaved: () => Promise<void> }) {
  const t = useAdminT()
  const [title, setTitle] = useState('')
  const [body, setBody] = useState('')
  const [audience, setAudience] = useState<AnnouncementAudience>('all')
  const [error, setError] = useState('')
  const [ready, setReady] = useState<string>()
  const isNew = item === 'new'
  const current = item && item !== 'new' ? item : undefined
  if (item && ready !== item.toString()) {
    setReady(item.toString())
    setTitle(current?.title ?? '')
    setBody(current?.body ?? '')
    setAudience(current?.audience ?? 'all')
    setError('')
  }
  const save = useMutation({
    mutationFn: () => isNew
      ? adminApi.createAnnouncement({ title, body, audience })
      : adminApi.updateAnnouncement(current!.id, { title, body, audience }),
    onSuccess: async () => { await onSaved(); onClose() },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  return <Modal open={!!item} onOpenChange={(open) => { if (!open) onClose() }} title={isNew ? t('New announcement') : t('Edit')} description={t('Publishing sends a notification to every recipient in the selected audience. Published notices cannot be edited.')} contentClassName="admin-dialog">
    <Field label={t('Title')}><input value={title} maxLength={120} onChange={(event) => setTitle(event.target.value)} /></Field>
    <Field label={t('Body')}><textarea value={body} rows={7} maxLength={6000} onChange={(event) => setBody(event.target.value)} /></Field>
    <Field label={t('Audience')}><select value={audience} onChange={(event) => setAudience(event.target.value as AnnouncementAudience)}>
      {audiences.map((option) => <option key={option.value} value={option.value}>{t(option.label)}</option>)}
    </select></Field>
    {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
    <div className="admin-dialog-actions">
      <Button onClick={onClose}>{t('Cancel')}</Button>
      <Button variant="primary" onClick={() => save.mutate()} disabled={save.isPending || title.trim().length < 3 || body.trim().length < 3}>{t('Save')}</Button>
    </div>
  </Modal>
}
