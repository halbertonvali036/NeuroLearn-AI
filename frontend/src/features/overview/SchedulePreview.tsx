import { useQuery } from '@tanstack/react-query'
import { ArrowUpRight, CalendarDays, CheckCircle2, ChevronLeft, ChevronRight, Clock3 } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { Button, Empty, ErrorState, Panel, Pill, Skeleton } from '../../components/ui'
import { day } from '../../domain/learning'
import type { Task } from '../../domain/models'
import { backendMode, http } from '../../services/http'

export function SchedulePreview({ today, tasks }: { today: string; tasks: Task[] }) {
  const { t, i18n } = useTranslation()
  const [selectedDate, setSelectedDate] = useState<string>()
  const selected = selectedDate ?? today
  const selectedDay = new Date(`${selected}T12:00:00`)
  const weekStart = day(selectedDay, -(selectedDay.getDay() + 6) % 7)
  const dates = Array.from({ length: 7 }, (_, index) => day(new Date(`${weekStart}T12:00:00`), index))
  const weekEnd = dates[6]
  const schedule = useQuery({
    queryKey: ['tasks', weekStart, weekEnd],
    enabled: backendMode,
    queryFn: () => http.tasks(weekStart, weekEnd),
  })
  const current = backendMode ? schedule.data ?? [] : tasks
  const planned = current.filter((task) => task.date === selected)
  const short = new Intl.DateTimeFormat(i18n.language, { weekday: 'short' })
  const full = new Intl.DateTimeFormat(i18n.language, { weekday: 'long', month: 'long', day: 'numeric' })
  const month = new Intl.DateTimeFormat(i18n.language, { month: 'long', year: 'numeric' })

  return <Panel title={t('My schedule')} subtitle={month.format(selectedDay)} className="schedule-preview"
    action={<div className="actions">
      <Button variant="ghost" size="icon" aria-label={t('Previous week')} onClick={() => setSelectedDate(day(selectedDay, -7))}><ChevronLeft size={18}/></Button>
      <Button variant="ghost" size="icon" aria-label={t('Next week')} onClick={() => setSelectedDate(day(selectedDay, 7))}><ChevronRight size={18}/></Button>
    </div>}>
    <div className="week-strip" role="group" aria-label={t('Choose a study day')}>
      {dates.map((date) => {
        const calendarDate = new Date(`${date}T12:00:00`)
        return <button type="button" key={date} onClick={() => setSelectedDate(date)} aria-pressed={date === selected}
          aria-current={date === today ? 'date' : undefined} aria-label={full.format(calendarDate)}>
          <span>{short.format(calendarDate)}</span><strong>{calendarDate.getDate()}</strong>
          <i data-has-task={current.some((task) => task.date === date)} aria-hidden="true"/>
        </button>
      })}
    </div>
    <div className="between"><h3>{selected === today ? t('Daily study plan') : full.format(selectedDay)}</h3>
      <Link className="text-link" to={`/app/planner?date=${selected}`}>{t('Open study plan')} <ArrowUpRight size={15}/></Link></div>
    {backendMode && schedule.isPending ? <Skeleton label={t('Loading study plan')}/> : schedule.isError
      ? <ErrorState message={t('Could not load your study plan.')} retry={() => void schedule.refetch()}/>
      : planned.length ? <div className="rows">{planned.slice(0, 4).map((task) => <div key={task.id} className="row">
        <div className="row-label">
          <span className={`icon-box tone-${task.done ? 'mastered' : task.kind === 'deadline' ? 'amber' : 'blue'}`}>
            {task.done ? <CheckCircle2 size={17}/> : task.kind === 'deadline' ? <CalendarDays size={17}/> : <Clock3 size={17}/>}
          </span>
          <div><strong>{task.title}</strong><p>{task.kind === 'deadline' ? t('Deadline') : t('{{count}} min', { count: task.minutes })}</p></div>
        </div>
        <Pill tone={task.done ? 'mastered' : undefined}>{t(task.done ? 'Done' : task.priority)}</Pill>
      </div>)}</div> : <Empty title={t('Nothing scheduled for this day')}/>}
  </Panel>
}
