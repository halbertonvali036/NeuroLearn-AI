import { CalendarDays, Check, Clock3, Plus, Sparkles } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useApp, useWorkspace } from '../../app/store'
import { Button, Empty, Modal, PageHeading, Panel, Pill } from '../../components/ui'
import { day, displayDay, newId, now, scheduleStudy, weakConcepts } from '../../domain/learning'
import type { Task } from '../../domain/models'

export default function PlannerPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const [week, setWeek] = useState(false)
  const [params] = useSearchParams()
  const requestedDate = params.get('date') ?? ''
  const [selectedDate, setSelectedDate] = useState(() => /^\d{4}-\d{2}-\d{2}$/.test(requestedDate) && Number.isFinite(Date.parse(requestedDate)) ? requestedDate : day())
  const [available, setAvailable] = useState(90)
  const [editing, setEditing] = useState<Task | 'new'>()
  const dates = Array.from({ length: week ? 7 : 1 }, (_, index) => day(new Date(`${selectedDate}T12:00:00`), index))
  const weak = weakConcepts(workspace.concepts)

  function autoPlan() {
    const base = workspace.tasks
    const additions = scheduleStudy(workspace.concepts, base, new Date(`${selectedDate}T12:00:00`), available, dates.length)
    if (!additions.length) { notify('No new blocks fit, or your weak concepts are already scheduled.'); return }
    update((current) => ({ ...current, tasks: [...current.tasks, ...additions] }))
    notify(`Scheduled ${additions.filter((task) => task.kind === 'study').length} practice blocks.`)
  }
  function toggle(task: Task) {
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
    update((current) => ({ ...current, tasks: original ? current.tasks.map((item) => item.id === task.id ? task : item) : [...current.tasks, task] }))
    if (!dates.includes(task.date)) setSelectedDate(task.date)
    setEditing(undefined)
    notify(original ? 'Task updated.' : 'Task added.')
  }
  const original = editing && editing !== 'new' ? editing : undefined
  return <>
    <PageHeading eyebrow="MAKE TIME TO LEARN" title={t('Study Planner')} description={t('Build a realistic schedule around deadlines and the concepts that need attention.')} actions={<Button variant="primary" onClick={() => setEditing('new')}><Plus size={17} /> Add task</Button>} />
    <div className="split-layout">
      <Panel title={t('Schedule')} action={<div className="actions"><Button size="small" aria-pressed={!week} onClick={() => setWeek(false)}>{t('Daily')}</Button><Button size="small" aria-pressed={week} onClick={() => setWeek(true)}>{t('Weekly')}</Button></div>}>
        <label className="inline-label">Starting date <input type="date" value={selectedDate} onChange={(event) => { if (event.target.value) setSelectedDate(event.target.value) }} /></label>
        {dates.map((date) => {
          const tasks = workspace.tasks.filter((task) => task.date === date)
          return <div className="schedule-day" key={date}><h3><CalendarDays size={16} />{displayDay(date, { weekday: 'long', month: 'short', day: 'numeric' })}</h3>
            {!tasks.length ? <p className="muted">Nothing scheduled.</p> : tasks.map((task) => {
              const concept = workspace.concepts.find((item) => item.id === task.conceptId)
              return <div className="row schedule-row" key={task.id}><label className="task-label"><input type="checkbox" checked={task.done} onChange={() => toggle(task)} /><span className={task.done ? 'done' : ''}>{task.title}<small>{task.kind === 'deadline' ? 'Deadline' : `${task.minutes} min · ${task.kind}`}</small></span></label>
                <div className="actions"><Pill tone={task.priority === 'High' ? 'weak' : undefined}>{task.priority}</Pill>{concept && task.kind === 'study' && <Button asChild size="small"><Link to={`/app/exams?subject=${concept.subjectId}&concept=${concept.id}&mode=practice`}>Practice</Link></Button>}<Button size="small" variant="ghost" aria-label={`Reschedule ${task.title}`} onClick={() => setEditing(task)}>Edit</Button></div></div>
            })}
          </div>
        })}
      </Panel>
      <div className="stack">
        <Panel title="Auto-schedule" subtitle="Short practice blocks fit around existing tasks. A 5-minute break separates generated blocks.">
          <div className="form-stack"><label><Clock3 size={15} /> Available minutes per day<input type="number" min={15} max={120} value={available} onChange={(event) => setAvailable(event.target.valueAsNumber || 0)} /></label>
          <Button variant="primary" disabled={available < 15 || available > 120} onClick={autoPlan}><Sparkles size={16} /> {t('Generate study blocks')}</Button></div>
        </Panel>
        <Panel title={t('Recommended practice')} subtitle="Based on your latest concept mastery.">
          {weak.length ? <div className="rows">{weak.map((concept) => <div className="row" key={concept.id}><div><strong>{concept.name}</strong><p>{concept.mastery}% mastery</p></div><Button size="small" asChild><Link to={`/app/exams?subject=${concept.subjectId}&concept=${concept.id}&mode=practice`}>Practice {concept.name}</Link></Button></div>)}</div> : <Empty title="No weak concepts" description="Run a diagnostic to uncover new practice opportunities." />}
        </Panel>
      </div>
    </div>
    <Modal open={!!editing} onOpenChange={(open) => { if (!open) setEditing(undefined) }} title={original ? 'Edit or reschedule task' : 'Add a study task'} description="Set a task date, type and priority.">
      <form className="form-stack" onSubmit={save}>
        <label>Task title<input name="title" required maxLength={90} defaultValue={original?.title} /></label>
        <div className="form-grid"><label>Date<input type="date" name="date" required defaultValue={original?.date ?? selectedDate} /></label><label>Minutes<input type="number" name="minutes" min={5} max={120} required defaultValue={original?.minutes || 25} /></label></div>
        <div className="form-grid"><label>Type<select name="kind" defaultValue={original?.kind ?? 'study'}><option value="study">Study</option><option value="break">Break</option><option value="deadline">Exam deadline</option></select></label><label>Priority<select name="priority" defaultValue={original?.priority ?? 'Medium'}><option>High</option><option>Medium</option><option>Low</option></select></label></div>
        <Button type="submit" variant="primary"><Check size={16} /> Save task</Button>
      </form>
    </Modal>
  </>
}
