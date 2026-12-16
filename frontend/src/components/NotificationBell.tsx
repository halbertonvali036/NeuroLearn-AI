import * as Menu from '@radix-ui/react-dropdown-menu'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Bell, Check } from 'lucide-react'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { notifyApiError, useApp } from '../app/store'
import { http, inboxToken, inboxUrl, type NotificationMessage } from '../services/http'
import { Button } from './ui'
import './inbox.css'

const labels: Record<string, string> = {
  invitation: 'Classroom invitation', invitationAccepted: 'Invitation accepted', invitationDeclined: 'Invitation declined',
  joinRequest: 'New classroom request', joinAccepted: 'Classroom request accepted', joinRejected: 'Classroom request rejected',
  requestWithdrawn: 'Classroom request withdrawn', memberLeft: 'A learner left the classroom',
  assignment: 'New assignment', submission: 'Assignment submitted', graded: 'Assignment graded',
  teacherApplication: 'New teacher application', teacherApproved: 'Teacher application approved', teacherRejected: 'Teacher application rejected',
}

function destination(item: NotificationMessage) {
  if (item.classroomId) return `/app/teacher?room=${item.classroomId}`
  if (item.kind === 'teacherApplication') return '/admin/teachers'
  if (item.kind.startsWith('teacher')) return '/app/teacher'
  if (item.kind === 'document') return '/app/documents'
  if (item.kind === 'recommendation') return '/app/analytics'
  if (item.kind === 'deadline' || item.kind === 'study') return '/app/planner'
  return null
}

const affected = ['student-classrooms', 'classrooms', 'roster', 'teacher-assignments', 'student-assignments',
  'classroom-progress', 'teacher-application']

export function NotificationBell({ owner, language }: { owner: string; language?: string }) {
  const { t, i18n } = useTranslation(undefined, { lng: language })
  const client = useQueryClient()
  const [live, setLive] = useState(false)
  const [approved, setApproved] = useState(false)
  const [offset, setOffset] = useState(0)
  const [open, setOpen] = useState(false)
  const latest = useQuery({ queryKey: ['notifications', owner, 0], queryFn: () => http.notifications(),
    enabled: !approved, refetchInterval: live ? 60_000 : 10_000, retry: false })
  const older = useQuery({ queryKey: ['notifications', owner, offset], queryFn: () => http.notifications(offset),
    enabled: open && offset > 0 && !approved, retry: false })
  const page = offset ? older : latest
  const unread = (latest.data?.unread ?? 0) + Number(approved)
  const previous = useRef<string | null>()
  const signIn = t('Teacher application approved. Sign in again to access your classroom.')
  const title = useCallback((item: NotificationMessage) => labels[item.kind] ? `${t(labels[item.kind])}: ${item.title}` : item.title, [t])

  useEffect(() => {
    if (approved) return
    let stopped = false
    let retry: number | undefined
    let disconnect: (() => void) | undefined
    const sync = () => {
      if (!stopped) void client.invalidateQueries({ queryKey: ['notifications', owner] })
    }
    const offline = () => { if (!stopped) setLive(false) }
    const connected = () => { if (!stopped) { setLive(true); sync() } }
    void import('@microsoft/signalr').then(({ HubConnectionBuilder, HttpTransportType, LogLevel }) => {
      if (stopped) return
      const connection = new HubConnectionBuilder().withUrl(inboxUrl, {
        transport: HttpTransportType.LongPolling, withCredentials: false, accessTokenFactory: () => inboxToken(owner),
      }).configureLogging(LogLevel.None).withAutomaticReconnect([0, 2000, 5000, 10000]).build()
      const schedule = () => {
        offline()
        if (!stopped) retry = window.setTimeout(start, 15_000)
      }
      function start() { if (!stopped) void connection.start().then(connected, schedule) }
      connection.on('InboxChanged', (requiresLogin: boolean) => {
        if (stopped) return
        // Approval revokes the old session. Show the reauthentication prompt until the new login.
        if (requiresLogin) setApproved(true)
        else sync()
      })
      connection.onreconnecting(offline)
      connection.onreconnected(connected)
      connection.onclose(schedule)
      disconnect = () => { void connection.stop() }
      start()
    }).catch(offline)
    return () => { stopped = true; window.clearTimeout(retry); disconnect?.() }
  }, [owner, client, approved])

  useEffect(() => {
    if (approved) useApp.getState().notify(signIn)
  }, [approved, signIn])

  useEffect(() => {
    if (!latest.data) return
    const first = latest.data.items[0]
    const last = previous.current
    previous.current = first?.id ?? null
    if (last === undefined || !first || first.id === last) return
    const index = latest.data.items.findIndex(item => item.id === last)
    const incoming = latest.data.items.slice(0, index < 0 ? undefined : index)
    const message = incoming.find(item => !item.readAt && labels[item.kind]) ?? incoming.find(item => !item.readAt)
    if (message) useApp.getState().notify(title(message))
    if (incoming.some(item => item.classroomId || item.kind.startsWith('teacher'))) {
      for (const key of affected) void client.invalidateQueries({ queryKey: [key] })
      void client.invalidateQueries({ queryKey: ['admin', 'teacher-applications'] })
    }
  }, [latest.data, client, title])

  async function read(id?: string) {
    try {
      await http.markRead(id)
      await client.invalidateQueries({ queryKey: ['notifications', owner] })
    } catch (error) { notifyApiError(error) }
  }

  return <Menu.Root open={open} onOpenChange={value => {
    setOpen(value)
    if (!value) setOffset(0)
    else if (!approved) void latest.refetch()
  }}>
    <Menu.Trigger asChild><Button size="icon" variant="ghost" className="bell-button" aria-label={t('Notifications')}
      data-inbox={live && !approved ? 'live' : 'polling'}>
      <Bell size={19} /><span aria-live="polite" className="inbox-count">{unread > 0 ? unread : null}</span>
    </Button></Menu.Trigger>
    <Menu.Portal><Menu.Content className="dropdown-content inbox-menu" align="end" sideOffset={10} collisionPadding={10}>
      <div className="inbox-head"><Menu.Label>{t('Notifications')} · {unread}</Menu.Label>
        {!!unread && !approved && <Menu.Item onSelect={e => { e.preventDefault(); void read() }}>{t('Mark all as read')}</Menu.Item>}
      </div>
      {approved ? <Menu.Item asChild><Link to="/auth/login" onClick={() => useApp.getState().signedOut()}>{signIn}</Link></Menu.Item>
        : page.isPending ? <p>{t('Loading notifications')}</p>
        : page.isError ? <Menu.Item onSelect={e => { e.preventDefault(); void page.refetch() }}>{t('Could not load notifications.')} {t('Retry')}</Menu.Item>
        : !page.data.items.length ? <p>{t('You’re all caught up.')}</p>
        : page.data.items.map(item => {
          const to = destination(item)
          const text = <><strong>{title(item)}</strong><time dateTime={item.at}>{new Date(item.at).toLocaleString(language ?? i18n.language)}</time></>
          return <div key={item.id} className="inbox-row" data-unread={!item.readAt}>
            {to ? <Menu.Item asChild><Link to={to} onClick={() => { if (!item.readAt) void read(item.id) }}>{text}</Link></Menu.Item> : <div>{text}</div>}
            {!item.readAt && <Menu.Item aria-label={t('Mark as read')} title={t('Mark as read')} onSelect={e => {
              e.preventDefault(); void read(item.id)
            }}><Check size={17} /></Menu.Item>}
          </div>
        })}
      {!approved && <div className="inbox-pages">
        {offset > 0 && <Menu.Item onSelect={e => { e.preventDefault(); setOffset(offset - 20) }}>{t('Newer')}</Menu.Item>}
        {offset + 20 < (latest.data?.total ?? 0) && <Menu.Item onSelect={e => { e.preventDefault(); setOffset(offset + 20) }}>{t('Older')}</Menu.Item>}
      </div>}
    </Menu.Content></Menu.Portal>
  </Menu.Root>
}
