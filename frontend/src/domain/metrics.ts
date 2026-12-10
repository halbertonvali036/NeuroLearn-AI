import { average, day, weakConcepts } from './learning'
import type { Workspace } from './models'

export function learningMetrics(workspace: Workspace, date = new Date()) {
  const formatter = workspace.preferences.timeZone && new Intl.DateTimeFormat('sv-SE', { dateStyle: 'short', timeZone: workspace.preferences.timeZone })
  const calendarDay = (timestamp: Date) => formatter ? formatter.format(timestamp) : day(timestamp)
  const today = calendarDay(date)
  const calendar = new Date(`${today}T12:00:00`)
  const week = day(calendar, -6)
  const subjects = workspace.subjects.map((subject) => {
    const measured = workspace.concepts.filter((concept) => concept.subjectId === subject.id && concept.evidenceCount !== 0)
    return { ...subject, mastery: average(measured.map((concept) => concept.mastery)), assessed: measured.length }
  })
  const studySeries = Array.from({ length: 7 }, (_, index) => {
    const current = day(calendar, index - 6)
    return {
      date: current,
      minutes: workspace.study.filter((entry) => calendarDay(new Date(entry.at)) === current).reduce((sum, entry) => sum + entry.minutes, 0),
    }
  })
  const trend = [...workspace.assessments].reverse().map((assessment) => ({
    date: assessment.at,
    mastery: average(workspace.concepts.flatMap((concept) => assessment.mastery[concept.id] ?? [])),
    score: assessment.score,
  }))
  const activity = [
    ...workspace.study.map((entry) => ({ id: entry.id, title: entry.title, detail: `${entry.minutes} min`, at: entry.at, kind: entry.kind })),
    ...workspace.assessments.map((entry) => ({ id: entry.id, title: `${workspace.subjects.find((subject) => subject.id === entry.subjectId)?.name ?? 'Assessment'} ${entry.mode}`, detail: `${entry.score}% score`, at: entry.at, kind: entry.mode })),
  ].sort((first, second) => second.at.localeCompare(first.at))
  return {
    mastery: average(workspace.concepts.map((concept) => concept.mastery)),
    mastered: workspace.concepts.filter((concept) => concept.mastery >= 75).length,
    subjects, studySeries, trend, activity,
    weak: weakConcepts(workspace.concepts),
    weeklyMinutes: studySeries.reduce((sum, entry) => sum + entry.minutes, 0),
    previousMinutes: workspace.study.filter((entry) => {
      const entryDay = calendarDay(new Date(entry.at))
      return entryDay >= day(calendar, -13) && entryDay < week
    }).reduce((sum, entry) => sum + entry.minutes, 0),
    dailyTasks: workspace.tasks.filter((task) => task.date === today && task.kind === 'study'),
    upcoming: workspace.tasks.filter((task) => task.kind === 'deadline' && task.date >= today && !task.done).sort((a, b) => a.date.localeCompare(b.date)),
  }
}
