import type { Answer, Assessment, AssessmentMode, Concept, Difficulty, Flashcard, Question, Rating, Task, Workspace } from './models'

export const newId = () => crypto.randomUUID()
export const now = () => new Date().toISOString()
export function day(date = new Date(), offset = 0) {
  const local = new Date(date)
  local.setDate(local.getDate() + offset)
  return `${local.getFullYear()}-${String(local.getMonth() + 1).padStart(2, '0')}-${String(local.getDate()).padStart(2, '0')}`
}
export const displayDay = (date: string, options: Intl.DateTimeFormatOptions = { month: 'short', day: 'numeric' }) =>
  new Date(date.length === 10 ? `${date}T12:00:00` : date).toLocaleDateString(document.documentElement.lang || 'en', options)
export const average = (values: number[]) => values.length ? Math.round(values.reduce((sum, n) => sum + n, 0) / values.length) : 0
export const masteryState = (value: number) => value < 50 ? 'Weak' : value < 75 ? 'Developing' : 'Mastered'
export const weakConcepts = (concepts: Concept[]) => concepts.filter((c) => c.evidenceCount !== 0 && c.mastery < 50).sort((a, b) => a.mastery - b.mastery)
export const score = (answers: Answer[]) => average(answers.map((answer) => answer.correct ? 100 : 0))

export function updateMastery(concepts: Concept[], answers: Answer[], mode: AssessmentMode) {
  const weight = mode === 'diagnostic' ? 0.6 : 0.4
  return concepts.map((concept) => {
    const evidence = answers.filter((answer) => answer.conceptId === concept.id)
    return evidence.length ? { ...concept, mastery: Math.round(concept.mastery * (1 - weight) + score(evidence) * weight) } : concept
  })
}

const difficulties: Difficulty[] = ['intro', 'standard', 'challenge']
export function nextQuestion(bank: Question[], used: Answer[], initial: Difficulty) {
  const start = difficulties.indexOf(initial)
  const level = used.reduce((current, answer) => Math.max(0, Math.min(2, current + (answer.correct ? 1 : -1))), start)
  const remaining = bank.filter((question) => !used.some((answer) => answer.questionId === question.id))
  const unseen = remaining.filter((question) => !used.some((answer) => answer.conceptId === question.conceptId))
  return (unseen.length ? unseen : remaining).slice().sort((first, second) =>
    Math.abs(difficulties.indexOf(first.difficulty) - level) - Math.abs(difficulties.indexOf(second.difficulty) - level))[0]
}

export function completeAssessment(workspace: Workspace, session: { id: string; subjectId: string; mode: AssessmentMode; answers: Answer[]; at: string }) {
  if (!session.answers.length || workspace.assessments.some((entry) => entry.id === session.id)) return workspace
  const concepts = updateMastery(workspace.concepts, session.answers, session.mode)
  const entry: Assessment = { ...session, score: score(session.answers), mastery: Object.fromEntries(concepts.map((c) => [c.id, c.mastery])) }
  return { ...workspace, concepts, assessments: [entry, ...workspace.assessments] }
}

export function scheduleStudy(concepts: Concept[], tasks: Task[], start: Date, available: number, days: number): Task[] {
  const budget = Math.max(0, Math.min(120, Math.floor(available)))
  const active = tasks.filter((task) => task.kind === 'study' && task.date >= day(start))
  const queued = weakConcepts(concepts).filter((concept) => !active.some((task) => task.conceptId === concept.id))
  const result: Task[] = []
  for (let offset = 0; offset < days && queued.length; offset += 1) {
    const date = day(start, offset)
    const booked = tasks.filter((task) => task.date === date && task.kind !== 'deadline').reduce((sum, task) => sum + task.minutes, 0)
    let remaining = budget - booked
    let blocks = 0
    while (queued.length && remaining >= (blocks ? 20 : 15) && blocks < 3) {
      const concept = queued.shift()!
      if (blocks) {
        result.push({ id: `break-${date}-${concept.id}`, title: 'Take a short break', date, minutes: 5, priority: 'Low', done: false, kind: 'break', generated: true })
        remaining -= 5
      }
      const minutes = Math.min(25, remaining)
      result.push({ id: `practice-${concept.id}-${date}`, title: `Practice ${concept.name}`, date, minutes, priority: 'High', done: false, kind: 'study', conceptId: concept.id, generated: true })
      remaining -= minutes
      blocks += 1
    }
  }
  return result
}

export function rateCard(card: Flashcard, rating: Rating, date: Date): Flashcard {
  const intervals = { Again: 0, Hard: Math.max(1, Math.ceil(card.interval * 1.25)), Good: Math.max(2, card.interval * 2), Easy: Math.max(4, card.interval * 3) }
  const interval = intervals[rating]
  return { ...card, interval, due: day(date, interval) }
}
