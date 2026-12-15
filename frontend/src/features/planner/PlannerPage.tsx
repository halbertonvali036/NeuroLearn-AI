import { CalendarDays, Check, Clock3, Plus, Sparkles } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, Modal, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { day, displayDay, newId, now, scheduleStudy, weakConcepts } from '../../domain/learning'
import type { Task } from '../../domain/models'
import { backendMode, http, type GeneratedPlan } from '../../services/http'

export default function PlannerPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const [week, setWeek] = useState(false)
  const [params] = useSearchParams()
  const requestedDate = params.get('date') ?? ''
  const [selectedDate, setSelectedDate] = useState(() => /^\d{4}-\d{2}-\d{2}$/.test(requestedDate) && Number.isFinite(Date.parse(requestedDate)) ? requestedDate :
    backendMode && workspace.preferences.timeZone ? new Intl.DateTimeFormat('sv-SE', { dateStyle: 'short', timeZone: workspace.preferences.timeZone }).format() : day())
  const [available, setAvailable] = useState(90)
  const [editing, setEditing] = useState<Task | 'new'>()
  const [busy, setBusy] = useState(false)
  const [warnings, setWarnings] = useState<string[]>([])
  const [lastPlan, setLastPlan] = useState<GeneratedPlan>()
  const [explanation, setExplanation] = useState<string>()
  const [explaining, setExplaining] = useState(false)
  const dates = Array.from({ length: week ? 7 : 1 }, (_, index) => day(new Date(`${selectedDate}T12:00:00`), index))
  const serverTasks = useQuery({ queryKey: ['tasks', selectedDate, dates.at(-1)], enabled: backendMode,
    queryFn: () => http.tasks(selectedDate, dates.at(-1)!) })
  const weak = backendMode ? workspace.concepts.filter((concept) => !!concept.evidenceCount && concept.mastery < 70) : weakConcepts(workspace.concepts)

  async function mutate(action: () => Promise<void>) {
    if (busy) return
    setBusy(true)
    try { await action(); await Promise.all([useApp.getState().refresh(), serverTasks.refetch()]) }
    catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
  }

  function autoPlan(regenerate = false) {
    if (backendMode) {
      void mutate(async () => {
        const result = await http.generatePlan(selectedDate, dates.length, available, regenerate)
        setWarnings(result.warnings)
        setLastPlan(result)
        setExplanation(undefined)
        notify(result.tasks.length ? `Scheduled ${result.tasks.filter((task) => task.kind === 'study').length} practice blocks.` : 'No new study blocks were scheduled.')
      })
      return
    }
    const base = workspace.tasks
    const additions = scheduleStudy(workspace.concepts, base, new Date(`${selectedDate}T12:00:00`), available, dates.length)
    if (!additions.length) { notify('No new blocks fit, or your weak concepts are already scheduled.'); return }
    update((current) => ({ ...current, tasks: [...current.tasks, ...additions] }))
    notify(`Scheduled ${additions.filter((task) => task.kind === 'study').length} practice blocks.`)
  }
  async function explainPlan() {
    if (!lastPlan || explaining) return
    setExplaining(true)
    try { setExplanation((await http.explainPlan(lastPlan)).explanation) }
    catch (error) { notifyApiError(error) }
    finally { setExplaining(false) }
  }
  function toggle(task: Task) {
    if (backendMode) { void mutate(async () => { await http.completeTask(task.id, !task.done) }); return }
    const concept = workspace.concepts.find((item) => item.id === task.conceptId)
    update((current) => ({
      ...current,
      tasks: current.tasks.map((item) => item.id === task.id ? { ...item, done: !item.done } : item),
      study: current.study.filter((entry) => entry.id !== `task-${task.id}`).concat(!task.done && task.kind === 'study'
        ? [{ id: `task-${task.id}`, title: task.title, minutes: task.minutes, at: now(), kind: 'study', subjectId: concept?.subjectId }] : []),
    }))
  }
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const title = String(form.get('title')).trim()
    if (!title) return
    const original = editing !== 'new' ? editing : undefined
    const kind = String(form.get('kind')) as Task['kind']
    const task: Task = { id: original?.id ?? newId(), title, date: String(form.get('date')), priority: String(form.get('priority')) as Task['priority'], minutes: kind === 'deadline' ? 0 : Number(form.get('minutes')), kind, done: original?.done ?? false, conceptId: original?.conceptId, generated: original?.generated }
    if (backendMode) {
      void mutate(async () => {
        const time = String(form.get('time') ?? '').split(':')
        task.startMinute = time.length === 2 ? Number(time[0]) * 60 + Number(time[1]) : undefined
        task.locked = form.get('locked') === 'on'
        await http.saveTask(task, !!original)
        if (!dates.includes(task.date)) setSelectedDate(task.date)
        setEditing(undefined)
        notify(original ? 'Task updated.' : 'Task added.')
      })
      return
    }
    update((current) => ({ ...current, tasks: original ? current.tasks.map((item) => item.id === task.id ? task : item) : [...current.tasks, task] }))
    if (!dates.includes(task.date)) setSelectedDate(task.date)
    setEditing(undefined)
    notify(original ? 'Task updated.' : 'Task added.')
  }
  const original = editing && editing !== 'new' ? editing : undefined
  return <>
    <PageHeading title={t('Study Planner')} description={t('Build a realistic schedule around deadlines and the concepts that need attention.')} actions={<Button variant="primary" onClick={() => setEditing('new')}><Plus size={17} /> {t('Add task')}</Button>} />
    <div className="split-layout">
      <Panel title={t('Schedule')} action={<div className="actions"><Button size="small" aria-pressed={!week} onClick={() => setWeek(false)}>{t('Daily')}</Button><Button size="small" aria-pressed={week} onClick={() => setWeek(true)}>{t('Weekly')}</Button></div>}>
        <label className="inline-label">{t('Starting date')} <input type="date" value={selectedDate} onChange={(event) => { if (event.target.value) setSelectedDate(event.target.value) }} /></label>
        {backendMode && serverTasks.isPending && <Skeleton label={t('Loading study schedule')} />}
        {serverTasks.isError && <ErrorState message={t('Couldn’t load the study schedule.')} retry={() => void serverTasks.refetch()} />}
         {(!backendMode || serverTasks.data) && dates.map((date) => {
          const tasks = (backendMode ? serverTasks.data ?? [] : workspace.tasks).filter((task) => task.date === date)
          return <div className="schedule-day" key={date}><h3><CalendarDays size={16} />{displayDay(date, { weekday: 'long', month: 'short', day: 'numeric' })}</h3>
            {!tasks.length ? <p className="muted">{t('Nothing scheduled.')}</p> : tasks.map((task) => {
              const concept = workspace.concepts.find((item) => item.id === task.conceptId)
               return <div className="row schedule-row" key={task.id}><label className="task-label"><input type="checkbox" checked={task.done} disabled={busy} onChange={() => toggle(task)} /><span className={task.done ? 'done' : ''}>{task.title}<small>{task.kind === 'deadline' ? t('Deadline') : `${task.startMinute != null ? `${formatTime(task.startMinute)} · ` : ''}${t('{{minutes}} min', { minutes: task.minutes })} · ${t(task.kind === 'study' ? 'Study' : 'Break')}`}</small>{task.reason && <small>{task.reason}</small>}</span></label>
                 <div className="actions"><Pill tone={task.priority === 'High' ? 'weak' : undefined}>{t(task.priority)}</Pill>{concept && task.kind === 'study' && <Button asChild size="small"><Link to={`/app/exams?subject=${concept.subjectId}&concept=${concept.id}&mode=practice`}>{t('Practice')}</Link></Button>}<Button size="small" variant="ghost" aria-label={t('Reschedule {{task}}', { task: task.title })} onClick={() => setEditing(task)}>{t('Edit')}</Button></div></div>
            })}
          </div>
        })}
      </Panel>
      <div className="stack">
        <Panel title={t('Auto-schedule')} subtitle={t('Short practice blocks fit around existing tasks. A 5-minute break separates generated blocks.')}>
          <div className="form-stack"><label><Clock3 size={15} /> {t('Available minutes per day')}<input type="number" min={15} max={120} value={available} onChange={(event) => setAvailable(event.target.valueAsNumber || 0)} /></label>
          <Button variant="primary" disabled={busy || available < 15 || available > 120} onClick={() => autoPlan()}><Sparkles size={16} /> {t('Generate study blocks')}</Button>
          {backendMode && <Button disabled={busy || available < 15 || available > 120} onClick={() => autoPlan(true)}>{t('Regenerate unlocked blocks')}</Button>}</div>
          {warnings.length > 0 && <ul className="muted list-disc pl-5">{warnings.map((warning) => <li key={warning}>{warning}</li>)}</ul>}
          {backendMode && lastPlan && <div className="stack compact">
            <Button size="small" disabled={explaining} onClick={() => void explainPlan()}><Sparkles size={15} /> {explaining ? t('Explaining…') : t('Explain this plan')}</Button>
            {explanation && <p className="muted">{explanation}</p>}
          </div>}
        </Panel>
        <Panel title={t('Recommended practice')} subtitle={t('Based on your latest concept mastery.')}>
           {weak.length ? <div className="rows">{weak.map((concept) => <div className="row" key={concept.id}><div><strong>{concept.name}</strong><p>{t('{{value}}% mastery', { value: concept.mastery })}</p></div><Button size="small" asChild><Link to={`/app/exams?subject=${concept.subjectId}&concept=${concept.id}&mode=practice`}>{t('Practice')} {concept.name}</Link></Button></div>)}</div> : <Empty title={t('No weak concepts')} description={t('Run a diagnostic to uncover new practice opportunities.')} />}
        </Panel>
      </div>
    </div>
    <Modal open={!!editing} onOpenChange={(open) => { if (!open) setEditing(undefined) }} title={original ? t('Edit or reschedule task') : t('Add a study task')} description={t('Set a task date, type and priority.')}>
      <form className="form-stack" onSubmit={save}>
        <label>{t('Task title')}<input name="title" required maxLength={90} defaultValue={original?.title} /></label>
        <div className="form-grid"><label>{t('Date')}<input type="date" name="date" required defaultValue={original?.date ?? selectedDate} /></label><label>{t('Minutes')}<input type="number" name="minutes" min={5} max={120} required defaultValue={original?.minutes || 25} /></label></div>
        <div className="form-grid"><label>{t('Type')}<select name="kind" defaultValue={original?.kind ?? 'study'}><option value="study">{t('Study')}</option><option value="break">{t('Break')}</option><option value="deadline">{t('Exam deadline')}</option></select></label><label>{t('Priority')}<select name="priority" defaultValue={original?.priority ?? 'Medium'}><option value={'High'}>{t('High')}</option><option value={'Medium'}>{t('Medium')}</option><option value={'Low'}>{t('Low')}</option></select></label></div>
        {backendMode && <><label>{t('Start time (optional)')}<input name="time" type="time" defaultValue={original?.startMinute != null ? formatTime(original.startMinute) : ''} /></label><label className="checkbox-row"><input type="checkbox" name="locked" defaultChecked={original?.locked} /> {t('Keep this task when regenerating')}</label></>}
        <Button type="submit" variant="primary" disabled={busy}><Check size={16} /> {t('Save task')}</Button>
      </form>
    </Modal>
  </>
}

const formatTime = (minutes: number) => `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`
