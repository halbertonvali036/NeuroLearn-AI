import { ClipboardList, GraduationCap, LogOut, Plus, RefreshCw, Save, Trash2, UserPlus, Users, X } from 'lucide-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { classroomApi } from './classroomApi'
import { StudentClassrooms } from './StudentClassrooms'
import { notifyApiError, useAccount, useApp } from '../../app/store'
import { Button, Empty, ErrorState, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { isTeacher } from '../../services/roles'
import { backendMode, http, type ClassroomSummary, type TeacherApplicationMine, type TeacherApplicationStatus } from '../../services/http'

const errorMessage = (error: unknown, fallback: string) => error instanceof Error ? error.message : fallback

function formatDateTime(value: string, language: string) {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return '—'
  return new Intl.DateTimeFormat(language, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

function localInputValue(date: Date) {
  const pad = (value: number) => String(value).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`
}

const statusTone: Record<TeacherApplicationStatus, string> = { Pending: 'amber', Approved: 'green', Rejected: 'red', Withdrawn: 'slate' }

export default function RealTeacherPage() {
  const { t } = useTranslation()
  const application = useQuery({ queryKey: ['teacher-application'], queryFn: http.teacherApplication })
  return <>
    <PageHeading title={t('Teacher Portal')} description={t('Join a classroom, complete assignments or apply for teacher access.')} />
    <StudentClassrooms />
    {application.isLoading ? <Skeleton label={t('Loading teacher access…')} />
      : application.isError ? <ErrorState message={errorMessage(application.error, t('Teacher access could not be loaded.'))} retry={() => void application.refetch()} />
        : application.data ? (application.data.isTeacher ? <TeacherWorkspace /> : <TeacherOnboarding mine={application.data} />) : null}
  </>
}

function TeacherOnboarding({ mine }: { mine: TeacherApplicationMine }) {
  const { t, i18n } = useTranslation()
  const { notify } = useApp()
  const queryClient = useQueryClient()
  const application = mine.application
  const pending = application?.status === 'Pending'
  const submit = useMutation({
    mutationFn: http.submitTeacherApplication,
    onSuccess: async () => { notify(t('Teacher application submitted for review.')); await queryClient.invalidateQueries({ queryKey: ['teacher-application'] }) },
  })
  const withdraw = useMutation({
    mutationFn: (id: string) => http.withdrawTeacherApplication(id),
    onSuccess: async () => { notify(t('Teacher application withdrawn.')); await queryClient.invalidateQueries({ queryKey: ['teacher-application'] }) },
  })
  function submitForm(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    submit.mutate({
      fullName: String(data.get('fullName') ?? '').trim(),
      institution: String(data.get('institution') ?? '').trim(),
      subjectArea: String(data.get('subjectArea') ?? '').trim(),
      motivation: String(data.get('motivation') ?? '').trim(),
    })
  }
  return <div className="teacher-onboarding">
    {application && <Panel title={t('Your application')} action={<Pill tone={statusTone[application.status]}>{t(application.status)}</Pill>}>
      <dl className="teacher-details">
        <div><dt>{t('Status')}</dt><dd><Pill tone={statusTone[application.status]}>{t(application.status)}</Pill></dd></div>
        <div><dt>{t('Submitted')}</dt><dd>{formatDateTime(application.createdAt, i18n.language)}</dd></div>
        <div><dt>{t('Full name')}</dt><dd>{application.fullName}</dd></div>
        <div><dt>{t('Institution')}</dt><dd>{application.institution}</dd></div>
        <div><dt>{t('Subject area')}</dt><dd>{application.subjectArea}</dd></div>
        <div><dt>{t('Review note')}</dt><dd>{application.reviewNote || '—'}</dd></div>
      </dl>
      {pending && <div className="teacher-form-actions">
        <p className="muted">{t('A SuperAdmin will review your application. Submitting it does not grant any role or access.')}</p>
        <Button variant="danger" onClick={() => withdraw.mutate(application.id)} disabled={withdraw.isPending}><X size={15} />{withdraw.isPending ? t('Withdrawing…') : t('Withdraw application')}</Button>
      </div>}
      {withdraw.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(withdraw.error, t('The request could not be completed.'))}</p>}
    </Panel>}
    {pending ? null : <Panel title={t('Apply to become a teacher')} subtitle={t('Only a SuperAdmin can approve teacher access. Your account keeps its current role until then.')}>
      {application?.status === 'Rejected' && <p className="teacher-notice">{t('Your previous application was rejected. You can update it and apply again.')}</p>}
      <form className="form-stack" key={application?.id ?? 'new-application'} onSubmit={submitForm}>
        <label>{t('Full name')}<input name="fullName" required minLength={2} maxLength={120} defaultValue={application?.fullName ?? ''} autoComplete="name" /></label>
        <label>{t('Institution')}<input name="institution" required minLength={2} maxLength={160} defaultValue={application?.institution ?? ''} /></label>
        <label>{t('Subject area')}<input name="subjectArea" required minLength={2} maxLength={120} defaultValue={application?.subjectArea ?? ''} placeholder={t('For example Mathematics')} /></label>
        <label>{t('Why do you want to teach on NeuroLearn?')}<textarea name="motivation" required minLength={20} maxLength={2000} rows={5} defaultValue={application?.motivation ?? ''} placeholder={t('Describe your teaching experience and how you would use classrooms, assignments and progress reports.')} /></label>
        <div className="teacher-form-actions">
          <Button variant="primary" type="submit" disabled={submit.isPending}><GraduationCap size={16} />{submit.isPending ? t('Submitting…') : t('Submit application')}</Button>
        </div>
        {submit.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(submit.error, t('The request could not be completed.'))}</p>}
      </form>
    </Panel>}
  </div>
}

function TeacherWorkspace() {
  const { t } = useTranslation()
  const account = useAccount()
  const navigate = useNavigate()
  const { notify } = useApp()
  const queryClient = useQueryClient()
  const tokenHasTeacherRole = !!account && isTeacher(account)
  const classrooms = useQuery({ queryKey: ['classrooms'], queryFn: http.classrooms, enabled: tokenHasTeacherRole })
  const [params, setParams] = useSearchParams()
  const selectedId = params.get('room')
  const setSelectedId = (room?: string) => setParams(room ? { room } : {}, { replace: true })
  const [creating, setCreating] = useState(false)
  const selected = classrooms.data?.find((room) => room.id === selectedId) ?? classrooms.data?.[0]
  const create = useMutation({
    mutationFn: (name: string) => http.createClassroom(name),
    onSuccess: async (room) => {
      setCreating(false)
      setSelectedId(room.id)
      notify(t('Classroom created.'))
      await queryClient.invalidateQueries({ queryKey: ['classrooms'] })
    },
  })
  async function signOutAgain() {
    try { await http.logout(); useApp.getState().signedOut(); navigate('/auth/login') } catch (error) { notifyApiError(error) }
  }
  function createRoom(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    const name = String(data.get('name') ?? '').trim()
    if (name) create.mutate(name)
  }
  if (backendMode && !tokenHasTeacherRole) return <Panel title={t('Teacher access approved')}>
    <p className="muted">{t('Your account now has teacher access. Sign out and sign in again so your session receives the Teacher role.')}</p>
    <div className="actions"><Button onClick={() => void signOutAgain()}><LogOut size={16} />{t('Sign out')}</Button></div>
  </Panel>
  return <div className="teacher-workspace">
    <Panel title={t('Prepare classroom materials')} subtitle={t('Add concepts and generate questions before assigning an assessment.')}>
      <div className="actions">
        <Button asChild><Link to="/app/documents">{t('Upload documents')}</Link></Button>
        <Button asChild><Link to="/app/subjects">{t('Manage subjects')}</Link></Button>
        <Button asChild><Link to="/app/exams">{t('Generate questions')}</Link></Button>
        <Button asChild><Link to="/app/flashcards">{t('Generate flashcards')}</Link></Button>
      </div>
    </Panel>
    <div className="teacher-grid">
      <Panel title={t('Your classrooms')} subtitle={t('Invite learners, set assignments and follow progress.')}
        action={<Button size="small" onClick={() => setCreating((value) => !value)}><Plus size={15} />{t('New classroom')}</Button>}>
        {creating && <form className="teacher-inline-form" onSubmit={createRoom}>
          <label>{t('Classroom name')}<input name="name" required minLength={1} maxLength={80} autoFocus /></label>
          <Button size="small" variant="primary" type="submit" disabled={create.isPending}>{t('Create')}</Button>
          <Button size="small" variant="ghost" type="button" onClick={() => setCreating(false)}>{t('Cancel')}</Button>
        </form>}
        {create.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(create.error, t('The request could not be completed.'))}</p>}
        {classrooms.isLoading ? <Skeleton label={t('Loading classrooms…')} />
          : classrooms.isError ? <ErrorState message={errorMessage(classrooms.error, t('Classrooms could not be loaded.'))} retry={() => void classrooms.refetch()} />
            : classrooms.data && (classrooms.data.length === 0
              ? <Empty title={t('No classrooms yet')} description={t('Create your first classroom to invite learners and assign work.')} />
              : <ul className="teacher-room-list">{classrooms.data.map((room) => <li key={room.id}>
                <button type="button" className={`teacher-room-button${selected?.id === room.id ? ' active' : ''}`} aria-pressed={selected?.id === room.id} onClick={() => setSelectedId(room.id)}>
                  <strong>{room.name}</strong>
                  <span className="muted"><Users size={13} /> {room.acceptedStudents}/{room.students} {t('accepted')} · {room.assignments} {t('assignments')}</span>
                </button>
              </li>)}</ul>)}
      </Panel>

      {selected ? <RoomDetails key={selected.id} room={selected} onDeleted={() => setSelectedId(undefined)} /> : <Panel title={t('Classroom details')}><p className="muted">{t('Select or create a classroom to manage its roster and assignments.')}</p></Panel>}
    </div>
  </div>
}

function RoomDetails({ room, onDeleted }: { room: ClassroomSummary; onDeleted: () => void }) {
  const { t, i18n } = useTranslation()
  const { notify } = useApp()
  const queryClient = useQueryClient()
  const [renaming, setRenaming] = useState(false)
  const rename = useMutation({
    mutationFn: (name: string) => http.renameClassroom(room.id, name),
    onSuccess: async () => { setRenaming(false); notify(t('Classroom renamed.')); await queryClient.invalidateQueries({ queryKey: ['classrooms'] }) },
  })
  const remove = useMutation({
    mutationFn: () => http.deleteClassroom(room.id),
    onSuccess: async () => { notify(t('Classroom deleted.')); await queryClient.invalidateQueries({ queryKey: ['classrooms'] }); onDeleted() },
  })
  return <div className="teacher-workspace">
    <Panel title={room.name} subtitle={`${t('Created')} ${formatDateTime(room.createdAt, i18n.language)}`}
      action={<div className="actions">
        <Button size="small" variant="ghost" onClick={() => setRenaming((value) => !value)}><Save size={15} />{t('Rename')}</Button>
        <Button size="small" variant="danger" disabled={remove.isPending} onClick={() => { if (window.confirm(t('Delete this classroom? Its roster and assignments will be removed.'))) remove.mutate() }}><Trash2 size={15} />{t('Delete')}</Button>
      </div>}>
      {renaming && <form className="teacher-inline-form" onSubmit={(event) => {
        event.preventDefault()
        const name = String(new FormData(event.currentTarget).get('name') ?? '').trim()
        if (name) rename.mutate(name)
      }}>
        <label>{t('Classroom name')}<input name="name" required minLength={1} maxLength={80} defaultValue={room.name} autoFocus /></label>
        <Button size="small" variant="primary" type="submit" disabled={rename.isPending}>{t('Save')}</Button>
        <Button size="small" variant="ghost" type="button" onClick={() => setRenaming(false)}>{t('Cancel')}</Button>
      </form>}
      {rename.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(rename.error, t('The request could not be completed.'))}</p>}
      {remove.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(remove.error, t('The request could not be completed.'))}</p>}
    </Panel>
    <RosterPanel room={room} />
    <AssignmentsPanel room={room} />
    <ProgressPanel room={room} />
  </div>
}

function RosterPanel({ room }: { room: ClassroomSummary }) {
  const { t, i18n } = useTranslation()
  const { notify } = useApp()
  const queryClient = useQueryClient()
  const roster = useQuery({ queryKey: ['roster', room.id], queryFn: () => classroomApi.roster(room.id) })
  const invite = useMutation({
    mutationFn: (studentId: string) => http.inviteStudent(room.id, studentId),
    onSuccess: async () => { notify(t('Learner invited to the classroom.')); await Promise.all([queryClient.invalidateQueries({ queryKey: ['roster', room.id] }), queryClient.invalidateQueries({ queryKey: ['classrooms'] })]) },
  })
  const remove = useMutation({
    mutationFn: (studentId: string) => http.removeMember(room.id, studentId),
    onSuccess: async () => { notify(t('Learner removed from the classroom.')); await Promise.all([queryClient.invalidateQueries({ queryKey: ['roster', room.id] }), queryClient.invalidateQueries({ queryKey: ['classrooms'] }), queryClient.invalidateQueries({ queryKey: ['classroom-progress', room.id] }), queryClient.invalidateQueries({ queryKey: ['teacher-assignments', room.id] })]) },
  })
  const decision = useMutation({
    mutationFn: ({ id, accept }: { id: string; accept: boolean }) => classroomApi.decide(room.id, id, accept),
    onSettled: async () => {
      await Promise.all([['roster', room.id], ['classrooms'], ['classroom-progress', room.id]].map(queryKey => queryClient.invalidateQueries({ queryKey })))
    },
  })
  return <Panel title={t('Roster')} subtitle={t('Ask for the learner ID shown under My classrooms. Invitations expire in seven days.')}>
    <label>{t('Classroom ID')}<input readOnly value={room.id} onFocus={event => event.target.select()} /></label>
    {decision.error && <p role="alert">{decision.error.message}</p>}
    <form className="teacher-inline-form" onSubmit={(event) => {
      event.preventDefault()
      const form = event.currentTarget
      invite.mutate(String(new FormData(form).get('studentId')).trim(), { onSuccess: () => form.reset() })
    }}>
      <label>{t('Learner ID')}<input name="studentId" required maxLength={36} pattern="[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}" /></label>
      <Button size="small" type="submit" disabled={invite.isPending}><UserPlus size={14} />{t('Invite')}</Button>
    </form>
    {invite.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(invite.error, t('The request could not be completed.'))}</p>}
    {remove.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(remove.error, t('The request could not be completed.'))}</p>}
    <div className="teacher-section-gap">
      {roster.isLoading ? <Skeleton label={t('Loading roster…')} />
        : roster.isError ? <ErrorState message={errorMessage(roster.error, t('Roster could not be loaded.'))} retry={() => void roster.refetch()} />
          : roster.data && (roster.data.length === 0 ? <Empty title={t('No learners yet')} description={t('Enter a learner ID to send an invitation.')} />
            : <div className="teacher-table-wrap"><table className="teacher-table">
              <thead><tr><th>{t('Learner')}</th><th>{t('Status')}</th><th aria-label={t('Actions')} /></tr></thead>
              <tbody>{roster.data.map((member) => <tr key={member.studentId}>
                <td><strong>{member.name || member.studentId}</strong></td>
                <td><Pill tone={member.accepted ? 'green' : 'amber'}>{member.accepted ? t('Accepted') : member.requestedByStudent ? t('Pending') : t('Invited')}</Pill>
                  {member.expiresAt && <div>{t('Expires')}: {formatDateTime(member.expiresAt, i18n.language)}</div>}</td>
                <td>{member.requestedByStudent && !member.accepted ? <div className="actions">
                  <Button size="small" disabled={decision.isPending} onClick={() => decision.mutate({ id: member.id, accept: true })}>{t('Approve')}</Button>
                  <Button size="small" variant="ghost" disabled={decision.isPending} onClick={() => decision.mutate({ id: member.id, accept: false })}>{t('Reject')}</Button>
                </div> : <Button size="small" variant="ghost" onClick={() => remove.mutate(member.studentId)} disabled={remove.isPending}><Trash2 size={14} />{member.accepted ? t('Remove') : t('Revoke invitation')}</Button>}</td>
              </tr>)}</tbody>
            </table></div>)}
    </div>
  </Panel>
}

function AssignmentsPanel({ room }: { room: ClassroomSummary }) {
  const { t, i18n } = useTranslation()
  const { notify } = useApp()
  const queryClient = useQueryClient()
  const assignments = useQuery({ queryKey: ['teacher-assignments', room.id], queryFn: () => http.teacherAssignments(room.id) })
  const banks = useQuery({ queryKey: ['teacher-question-banks'], queryFn: classroomApi.banks })
  const create = useMutation({
    mutationFn: async (input: { title: string; dueAt: string; bankId: string }) => {
      const bank = banks.data?.find((item) => item.id === input.bankId)
      if (input.bankId && !bank) throw new Error(t('Select an available question bank.'))
      return classroomApi.assign(room.id, input.title, input.dueAt, bank)
    },
    onSuccess: async () => { notify(t('Assignment created.')); await Promise.all([queryClient.invalidateQueries({ queryKey: ['teacher-assignments', room.id] }), queryClient.invalidateQueries({ queryKey: ['classrooms'] })]) },
  })
  const remove = useMutation({
    mutationFn: (id: string) => http.deleteAssignment(room.id, id),
    onSuccess: async () => { notify(t('Assignment deleted.')); await Promise.all([queryClient.invalidateQueries({ queryKey: ['teacher-assignments', room.id] }), queryClient.invalidateQueries({ queryKey: ['classrooms'] }), queryClient.invalidateQueries({ queryKey: ['classroom-progress', room.id] })]) },
  })
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const title = String(data.get('title') ?? '').trim()
    const due = String(data.get('dueAt') ?? '')
    if (!title || !due) return
    create.mutate({ title, dueAt: new Date(due).toISOString(), bankId: String(data.get('bankId') ?? '') }, { onSuccess: () => form.reset() })
  }
  const earliest = localInputValue(new Date(Date.now() + 5 * 60_000))
  const latest = localInputValue(new Date(Date.now() + 365 * 24 * 60 * 60_000 - 60 * 60_000))
  return <Panel title={t('Assignments')} subtitle={t('Assignments are visible to accepted learners in this classroom.')}>
    <form className="teacher-inline-form teacher-assignment-form" onSubmit={submit}>
      <label>{t('Assignment title')}<input name="title" required maxLength={80} /></label>
      <label>{t('Assignment type')}<select name="bankId">
        <option value="">{t('Task · learner marks complete')}</option>
        {banks.data?.map((bank) => <option value={bank.id} key={bank.id}>
          {t('Assessment')} · {bank.subject} / {bank.topic} / {bank.name} ({Math.min(20, bank.questions)})
        </option>)}
      </select></label>
      <label>{t('Due date')}<input name="dueAt" type="datetime-local" required min={earliest} max={latest} /></label>
      <Button size="small" variant="primary" type="submit" disabled={create.isPending}><ClipboardList size={15} />{create.isPending ? t('Creating…') : t('Create assignment')}</Button>
    </form>
    {banks.isError && <ErrorState message={banks.error.message} retry={() => void banks.refetch()} />}
    {banks.data?.length === 0 && <Link to="/app/exams">{t('Generate questions to assign a graded assessment.')}</Link>}
    {create.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(create.error, t('The request could not be completed.'))}</p>}
    {remove.isError && <p className="teacher-notice teacher-notice-error" role="alert">{errorMessage(remove.error, t('The request could not be completed.'))}</p>}
    <div className="teacher-section-gap">
      {assignments.isLoading ? <Skeleton label={t('Loading assignments…')} />
        : assignments.isError ? <ErrorState message={errorMessage(assignments.error, t('Assignments could not be loaded.'))} retry={() => void assignments.refetch()} />
          : assignments.data && (assignments.data.length === 0 ? <Empty title={t('No assignments yet')} description={t('Create an assignment with a deadline for this classroom.')} />
            : <div className="teacher-table-wrap"><table className="teacher-table">
              <thead><tr><th>{t('Assignment')}</th><th>{t('Due')}</th><th>{t('Progress')}</th><th aria-label={t('Actions')} /></tr></thead>
              <tbody>{assignments.data.map((assignment) => <tr key={assignment.id}>
                <td><strong>{assignment.title}</strong>{assignment.isGraded && <Pill>{t('Assessment')}</Pill>}</td>
                <td className="teacher-nowrap">{formatDateTime(assignment.dueAt, i18n.language)}</td>
                <td>{assignment.completed}/{room.acceptedStudents} {t('completed')}</td>
                <td><Button size="small" variant="ghost" onClick={() => remove.mutate(assignment.id)} disabled={remove.isPending}><Trash2 size={14} />{t('Delete')}</Button></td>
              </tr>)}</tbody>
            </table></div>)}
    </div>
  </Panel>
}

function ProgressPanel({ room }: { room: ClassroomSummary }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const progress = useQuery({ queryKey: ['classroom-progress', room.id], queryFn: () => http.classroomProgress(room.id) })
  return <Panel title={t('Progress')} subtitle={t('Completion and scores for accepted learners in this classroom.')}
    action={<Button size="small" variant="ghost" onClick={() => {
      for (const key of [['classrooms'], ['roster', room.id], ['teacher-assignments', room.id], ['classroom-progress', room.id]])
        void queryClient.invalidateQueries({ queryKey: key })
    }} disabled={progress.isFetching}><RefreshCw size={14} />{t('Refresh')}</Button>}>
    {progress.isLoading ? <Skeleton label={t('Loading progress…')} />
      : progress.isError ? <ErrorState message={errorMessage(progress.error, t('Progress could not be loaded.'))} retry={() => void progress.refetch()} />
        : progress.data && (progress.data.members.length === 0 ? <Empty title={t('No accepted learners yet')} description={t('Progress appears once learners accept their classroom invitations.')} />
          : <>
            <div className="teacher-table-wrap"><table className="teacher-table">
              <thead><tr><th>{t('Learner')}</th><th>{t('Completed')}</th><th>{t('Average score')}</th></tr></thead>
              <tbody>{progress.data.members.map((member) => {
                const rows = progress.data.submissions.filter((row) => row.studentId === member.studentId)
                const scores = rows.map((row) => row.score).filter((score): score is number => typeof score === 'number')
                const average = scores.length ? Math.round(scores.reduce((sum, value) => sum + value, 0) / scores.length) : null
                return <tr key={member.studentId}>
                  <td><strong>{member.name}</strong></td>
                  <td>{rows.filter((row) => row.completed).length}/{room.assignments}</td>
                  <td>{average === null ? '—' : `${average}%`}</td>
                </tr>
              })}</tbody>
            </table></div>
            {progress.data.weaknesses.length > 0 && <div className="teacher-section-gap">
              <h3>{t('Concepts needing attention')}</h3>
              <div className="actions">{progress.data.weaknesses.map((item) => <Pill key={item.concept} tone="amber">{item.concept} · {item.learners} {t('learners')}</Pill>)}</div>
            </div>}
          </>)}
  </Panel>
}
