import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import { notifyApiError, useAccount, useApp } from '../../app/store'
import { Button, ErrorState, Panel, Pill, Skeleton } from '../../components/ui'
import type { StartAssessmentResult } from '../../services/contracts'
import { http } from '../../services/http'
import { classroomApi } from './classroomApi'

export function StudentClassrooms() {
  const { t, i18n } = useTranslation()
  const account = useAccount()
  const queryClient = useQueryClient()
  const rooms = useQuery({ queryKey: ['student-classrooms', account?.userId], queryFn: classroomApi.memberships })
  const [params] = useSearchParams()
  const request = useMutation({
    mutationFn: classroomApi.request,
    onSuccess: async () => { await rooms.refetch() },
  })
  const change = useMutation({
    mutationFn: ({ id, accept }: { id: string; accept: boolean }) => classroomApi.membership(id, accept),
    onSettled: async (_, __, { id }) => {
      await rooms.refetch()
      queryClient.removeQueries({ queryKey: ['student-assignments', id], type: 'inactive' })
    },
  })
  return <Panel title={t('My classrooms')} subtitle={t('Share your learner ID with your teacher to receive an invitation.')}
    action={<Button size="small" onClick={() => {
      void rooms.refetch()
      void queryClient.invalidateQueries({ queryKey: ['student-assignments'] })
    }} disabled={rooms.isFetching}>{t('Refresh')}</Button>}>
    <label>{t('Learner ID')}<input readOnly value={account?.userId ?? ''} onFocus={(event) => event.target.select()} /></label>
    <form className="teacher-inline-form" onSubmit={event => {
      event.preventDefault()
      const form = event.currentTarget
      request.mutate(String(new FormData(form).get('room')).trim(), { onSuccess: () => form.reset() })
    }}>
      <label>{t('Classroom ID')}<input name="room" required maxLength={36} pattern="[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}" /></label>
      <Button size="small" type="submit" disabled={request.isPending}>{t('Request to join')}</Button>
    </form>
    <p className="muted">{t('Requesting to join shares your name with the teacher and allows them to see your classroom work after approval.')}</p>
    {request.error && <p role="alert">{request.error.message}</p>}
    {change.error && <p role="alert" className="teacher-notice teacher-notice-error">{change.error.message}</p>}
    {rooms.isLoading ? <Skeleton label={t('Loading classrooms…')} />
      : rooms.isError ? <ErrorState message={rooms.error.message} retry={() => void rooms.refetch()} />
        : rooms.data?.length ? rooms.data.map((room) => <section className="teacher-membership" key={room.id}>
          <div className="teacher-form-actions">
            <div><strong>{room.name}</strong> · {room.teacher}</div>
            <div className="actions">
              {!room.acceptedAt && room.requestedByStudent && <Pill tone="amber">{t('Pending')}</Pill>}
              {!room.acceptedAt && !room.requestedByStudent && <Button size="small" variant="primary" disabled={change.isPending}
                onClick={() => change.mutate({ id: room.id, accept: true })}>{t('Accept invitation')}</Button>}
              <Button size="small" variant="ghost" disabled={change.isPending} onClick={() => {
                if (!room.acceptedAt || window.confirm(t('Leave this classroom? Your classroom submissions will be removed.')))
                  change.mutate({ id: room.id, accept: false })
              }}>{room.acceptedAt ? t('Leave classroom') : room.requestedByStudent ? t('Withdraw request') : t('Decline')}</Button>
            </div>
          </div>
          {!room.active ? <p className="muted">{t('This classroom is currently unavailable.')}</p>
            : room.acceptedAt ? <StudentAssignments key={String(params.get('room') === room.id)} room={room.id} expanded={params.get('room') === room.id} /> : <p className="muted">
            {t('Joining shares your display name, classroom assignment progress and scores with this teacher.')}
            {room.expiresAt && <> {t('Expires')}: {new Date(room.expiresAt).toLocaleString(i18n.language)}</>}
          </p>}
        </section>) : <p className="muted">{t('No classroom invitations or memberships yet.')}</p>}
  </Panel>
}

function StudentAssignments({ room, expanded }: { room: string; expanded: boolean }) {
  const { t, i18n } = useTranslation()
  const [open, setOpen] = useState(expanded)
  const tasks = useQuery({ queryKey: ['student-assignments', room], queryFn: () => classroomApi.assignments(room), enabled: open })
  const complete = useMutation({
    mutationFn: (id: string) => classroomApi.complete(room, id),
    onSuccess: async () => { await tasks.refetch() },
  })
  return <>
    <Button size="small" aria-expanded={open} onClick={() => setOpen(!open)}>{open ? t('Hide assignments') : t('View assignments')}</Button>
    {open && <>
      {complete.error && <p role="alert">{complete.error.message}</p>}
      {tasks.isLoading ? <Skeleton label={t('Loading assignments…')} />
        : tasks.isError ? <ErrorState message={tasks.error.message} retry={() => void tasks.refetch()} />
          : tasks.data?.length ? tasks.data.map((task) => <div key={task.id} className="teacher-membership">
            <strong>{task.title}</strong>
            <small className="muted">{t('Due')}: {new Date(task.dueAt).toLocaleString(i18n.language)}</small>
            {task.completed ? <Pill tone="green">{t('Completed')}{task.score != null && ` · ${task.score}%`}</Pill>
              : task.isAssessment ? <AssignedQuiz room={room} id={task.id} started={task.started} refresh={() => void tasks.refetch()} />
                : <Button size="small" disabled={complete.isPending} onClick={() => complete.mutate(task.id)}>{t('Mark complete')}</Button>}
          </div>) : <p className="muted">{t('No assignments yet')}</p>}
    </>}
  </>
}

function AssignedQuiz({ room, id, started, refresh }: { room: string; id: string; started: boolean; refresh: () => void }) {
  const { t } = useTranslation()
  const [session, setSession] = useState<StartAssessmentResult>()
  const start = useMutation({ mutationFn: () => classroomApi.start(room, id), onSuccess: (data) => setSession(data) })
  const answer = useMutation({
    mutationFn: ({ attempt, index, key }: { attempt: StartAssessmentResult; index: number; key: string }) =>
      http.answer(attempt.sessionId, attempt.question.id, index, key),
    onSuccess: (data, { attempt }) => {
      if (data.next) setSession({ ...attempt, question: data.next })
      else {
        setSession(undefined)
        refresh()
        void useApp.getState().refresh().catch(notifyApiError)
      }
    },
  })
  return <>
    {!session ? <Button size="small" disabled={start.isPending || !!answer.data?.result} onClick={() => start.mutate()}>
      {answer.data?.result ? `${t('Completed')} · ${answer.data.result.score}%` : started ? t('Resume assessment') : t('Start assessment')}
    </Button> : <fieldset className="teacher-quiz" key={session.question.id} disabled={answer.isPending || answer.isError}>
      <legend>{session.question.prompt}</legend>
      {session.question.options.map((option, index) => <Button key={index} onClick={() =>
        answer.mutate({ attempt: session, index, key: crypto.randomUUID() })}>{option}</Button>)}
    </fieldset>}
    {start.error && <p role="alert">{start.error.message}</p>}
    {answer.isError && <ErrorState message={answer.error.message} retry={() => answer.mutate(answer.variables)} />}
  </>
}
