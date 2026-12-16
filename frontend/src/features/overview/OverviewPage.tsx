import { Activity, ArrowRight, ArrowUpRight, BookOpen, CalendarDays, CircleCheck, Clock3, Flame, Sparkles, Target } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useAccount, useWorkspace } from '../../app/store'
import { ProfileAvatar } from '../../components/Avatar'
import Mascot, { type MascotState } from '../../components/Mascot'
import { MascotStage } from '../../components/MascotStage'
import { StudyChart } from '../../components/StudyChart'
import { SubjectGlyph } from '../../components/SubjectGlyph'
import { Button, Empty, ErrorState, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import { day, displayDay } from '../../domain/learning'
import { learningMetrics } from '../../domain/metrics'
import { backendMode, http, type Dashboard } from '../../services/http'
import { SchedulePreview } from './SchedulePreview'

type OverviewDashboard = Dashboard & {
  weakConcepts?: { id: string; subjectId: string; name: string; mastery: number }[]
  recommendations?: { conceptId: string; subjectId: string; name: string; action: string; mastery: number | null }[]
  goals?: { id: string; title: string; dailyMinutes: number | null; completed: boolean }[]
}

export default function OverviewPage() {
  const { t, i18n } = useTranslation()
  const workspace = useWorkspace()
  const account = useAccount()
  const metrics = learningMetrics(workspace)
  const location = useLocation()
  // Celebrating (fresh sign-in/sign-up) or a brief greeting wave, then settles into idle for the rest of the
  // visit - idle is what enables pointer tracking, occasional glances and the book page-turn below.
  const [pose, setPose] = useState<MascotState>(() => location.state?.greeted === true ? 'celebrating' : 'greeting')
  useEffect(() => {
    if (pose === 'idle') return
    const timer = window.setTimeout(() => setPose('idle'), pose === 'celebrating' ? 1100 : 2200)
    return () => window.clearTimeout(timer)
  }, [pose])
  const server = useQuery({
    queryKey: ['dashboard', workspace.assessments[0]?.id, workspace.study[0]?.id, workspace.tasks, workspace.concepts, workspace.preferences.timeZone],
    enabled: backendMode, queryFn: async (): Promise<OverviewDashboard> => http.dashboard(),
  })
  const analytics = useQuery({
    queryKey: ['analytics', workspace.assessments[0]?.id, workspace.study[0]?.id, workspace.preferences.timeZone],
    enabled: backendMode, queryFn: http.analytics,
  })
  if (backendMode && server.isPending) return <Skeleton label={t('Loading dashboard')}/>
  if (server.isError) return <ErrorState message={t('Could not load your dashboard.')} retry={() => void server.refetch()}/>

  const data = server.data
  const today = data?.today ?? metrics.studySeries.at(-1)!.date
  const study = analytics.data?.studyByDay.slice(-7) ?? metrics.studySeries
  const goal = data?.goals?.find((item) => !item.completed)
  const tasks = data?.dailyTasks ?? metrics.dailyTasks
  const finished = tasks.filter((task) => task.done).length
  const deadlines = data?.upcomingAssessments ?? metrics.upcoming
  const weekMinutes = data?.weeklyStudyMinutes ?? metrics.weeklyMinutes
  const timeZone = workspace.preferences.timeZone
  const localDay = timeZone && new Intl.DateTimeFormat('sv-SE', { dateStyle: 'short', timeZone })
  const activeDays = new Set(workspace.study.filter((entry) => entry.minutes > 0)
    .map(({ at }) => localDay ? localDay.format(new Date(at)) : day(new Date(at))))
  for (const entry of analytics.data?.studyByDay ?? []) if (entry.minutes > 0) activeDays.add(entry.date)
  const date = new Date(`${today}T12:00:00`)
  let streak = 0
  const start = activeDays.has(today) ? 0 : 1
  while (activeDays.has(day(date, -(streak + start)))) streak += 1
  const recommendations = data
    ? (data.recommendations ?? []).slice(0, 3)
    : metrics.weak.slice(0, 3).map((item) => ({ conceptId: item.id, subjectId: item.subjectId, name: item.name, action: 'practice', mastery: item.mastery }))
  const nextTask = tasks.find((task) => !task.done)
  const nextConcept = recommendations[0]
  const weak = data?.weakConcepts ?? metrics.weak
  const resource = nextConcept && workspace.documents.find((doc) => doc.subjectId === nextConcept.subjectId && doc.status === 'ready')
  const nextPath = nextTask ? `/app/planner?date=${today}` : nextConcept
    ? `/app/map?subject=${nextConcept.subjectId}&concept=${nextConcept.conceptId}`
    : workspace.subjects.length ? '/app/exams' : '/app/subjects'
  const nextName = nextTask?.title ?? nextConcept?.name
  const profileName = workspace.profile?.name.trim().split(/\s+/)[0] || (backendMode ? '' : 'Alex')
  const mastery = data ? data.mastery : metrics.mastery
  const todayMinutes = study.find((item) => item.date === today)?.minutes ?? 0
  const dailyTarget = goal?.dailyMinutes && goal.dailyMinutes > 0 ? goal.dailyMinutes : undefined
  const goalProgress = dailyTarget ? Math.min(100, Math.round(100 * todayMinutes / dailyTarget)) : tasks.length ? Math.round(100 * finished / tasks.length) : undefined
  const dateLabel = new Intl.DateTimeFormat(i18n.language, { weekday: 'long', month: 'long', day: 'numeric' }).format(date)
  const stats = [
    { title: t('Subject mastery'), value: mastery === null ? '—' : `${mastery}%`, detail: t('{{count}} concepts mastered', { count: data?.masteredConcepts ?? metrics.mastered }), tone: 'violet', icon: Target },
    { title: t('Study streak'), value: t('{{count}} days', { count: streak }), detail: t('Consecutive days with study time'), tone: 'amber', icon: Flame },
    { title: t('Completed tasks'), value: `${finished} / ${tasks.length}`, detail: t('Today’s study plan'), tone: 'mastered', icon: CircleCheck },
    { title: t('Study time'), value: t('{{count}} min', { count: weekMinutes }), detail: t('Last 7 days'), tone: 'blue', icon: Clock3 },
    { title: t('Upcoming assessments'), value: deadlines.length, detail: deadlines[0] ? displayDay(deadlines[0].date) : t('No upcoming deadlines'), tone: 'rose', icon: CalendarDays },
    { title: t('Daily learning goal'), value: goalProgress === undefined ? '—' : `${goalProgress}%`, detail: dailyTarget ? t('{{done}} / {{target}} min today', { done: todayMinutes, target: dailyTarget }) : tasks.length ? t('Today’s planned tasks') : t('No daily goal set'), tone: 'violet', icon: Sparkles },
  ]
  return <div className="command-center">
    <header className="dashboard-kicker between"><p className="eyebrow"><span className="status-point"/> {t('Learning overview')}</p><span><CalendarDays size={15}/> {dateLabel}</span></header>
    <section className="dashboard-hero">
      <div className="hero-copy">
        <span className="hero-tag"><ProfileAvatar userId={account?.userId} name={workspace.profile?.name || (backendMode ? t('Student workspace') : 'Alex Morgan')} hasAvatar={workspace.profile?.hasAvatar} version={workspace.profile?.avatarVersion} aria-hidden /> {t('Your learning, at a glance.')}</span>
        <h1>{t('Welcome back')}{profileName ? `, ${profileName}` : ''}</h1>
        <p>{goal?.title || workspace.profile?.goal || t('Build understanding one focused session at a time.')}</p>
        {nextName && <div className="hero-next"><span>{t('Up next')}</span> <strong>{nextName}</strong></div>}
        <div className="actions">
          <Button variant="primary" asChild><Link to={nextPath}>{t(nextName ? 'Continue learning' : workspace.subjects.length ? 'Start diagnostic' : 'Add a subject')} <ArrowRight size={17}/></Link></Button>
          <Link className="text-link hero-text-link" to="/app/planner">{t('Open study plan')} <ArrowUpRight size={15}/></Link>
        </div>
      </div>
      <div className="dashboard-mascot"><MascotStage state={pose} tracking idleRoam pageTurns paused={workspace.preferences.motion}/></div>
    </section>

    <div className="metric-grid">{stats.map(({ title, value, detail, tone, icon: Icon }) => <Panel className="metric-tile" key={title}>
      <span className={`icon-box tone-${tone}`}><Icon size={17}/></span><p>{title}</p><strong>{value}</strong><small>{detail}</small>
      {Icon === Sparkles && goalProgress !== undefined && <Progress value={goalProgress} label={title} tone={tone}/>}
    </Panel>)}</div>

    <div className="dashboard-columns">
      <div className="dashboard-column">
      <Panel title={t('Study activity')} subtitle={t('Time spent learning across your workspace')} action={<Pill>{t('Last 7 days')}</Pill>} className="study-panel">
        {backendMode && analytics.isPending ? <Skeleton label={t('Loading analytics')}/> : analytics.isError
          ? <ErrorState message={t('Could not load your analytics.')} retry={() => void analytics.refetch()}/>
          : <StudyChart series={study} animate={!workspace.preferences.motion && !window.matchMedia('(prefers-reduced-motion: reduce)').matches}/>}
        <div className="between chart-footer"><span><i/> {t('Study minutes')}</span><Link to="/app/analytics" className="text-link">{t('View analytics')} <ArrowRight size={15}/></Link></div>
      </Panel>
      <Panel title={t('My Subjects')} subtitle={t('Current understanding by subject')} action={<Link to="/app/subjects" className="text-link">{t('View all')} <ArrowUpRight size={15}/></Link>}>
        {metrics.subjects.length ? <div className="dashboard-subjects">{metrics.subjects.slice(0, 4).map((subject) =>
          <Link key={subject.id} className="dashboard-subject" to={`/app/subjects?subject=${subject.id}`}>
            <div className="between"><SubjectGlyph tone={subject.color}/><ArrowUpRight size={16} className="muted"/></div>
            <strong>{subject.name}</strong>
            <small>{subject.assessed ? t('{{count}}% mastery', { count: subject.mastery }) : t('Not assessed')}</small>
            {subject.assessed > 0 && <Progress value={subject.mastery} label={`${subject.name} · ${t('Subject mastery')}`} tone={subject.color}/>}
          </Link>
        )}</div> : <Empty title={t('No subjects added yet')} action={<Button asChild><Link to="/app/subjects">{t('Add a subject')}</Link></Button>}/>}
      </Panel>
      <Panel title={t('Recent activity')}>{metrics.activity.length ? <div className="rows">{metrics.activity.slice(0, 5).map((item) => <div className="row" key={item.id}><div className="row-label"><span className="icon-box tone-violet"><Activity size={16}/></span><div><strong>{item.title}</strong><p>{displayDay(item.at)}</p></div></div><span className="muted">{item.detail}</span></div>)}</div> : <Empty title={t('No activity logged yet')}/>}</Panel>
      </div>
      <div className="dashboard-column">
      <SchedulePreview today={today} tasks={workspace.tasks}/>
      <Panel title={t('AI Learning Assistant')} subtitle={t('Recommendations from your knowledge map')} className="assistant-panel"
        action={<span className="assistant-mascot"><Mascot state="reading" paused={workspace.preferences.motion}/></span>}>
        {recommendations.length ? <div className="rows">{recommendations.map((item) => <Link className="row" key={item.conceptId} to={`/app/map?subject=${item.subjectId}&concept=${item.conceptId}`}>
          <div><strong>{item.name}</strong><p>{t(item.action === 'diagnose' ? 'Diagnostic assessment' : item.action === 'reviewPrerequisites' ? 'Review prerequisites' : 'Recommended practice')}</p></div>
          <Pill tone={item.mastery !== null && item.mastery < 50 ? 'weak' : 'violet'}>{item.mastery === null ? t('Not assessed') : t('{{count}}% mastery', { count: item.mastery })}</Pill>
        </Link>)}</div> : <Empty title={t('No concepts recommended yet')} description={t('Add concepts or run a diagnostic to find your next step.')}/>}
        <div className="actions">
          <Button asChild size="small"><Link to={nextConcept ? `/app/tutor?subject=${nextConcept.subjectId}&concept=${nextConcept.conceptId}${resource ? `&document=${resource.id}` : ''}` : '/app/tutor'}><Sparkles size={15}/> {t('Ask AI Tutor')}</Link></Button>
          {nextConcept?.action === 'practice' && <Link className="text-link" to={`/app/exams?subject=${nextConcept.subjectId}&concept=${nextConcept.conceptId}&mode=practice`}>{t('Start focused practice')} <ArrowRight size={15}/></Link>}
          {resource && <Link className="text-link" to={`/app/documents?document=${resource.id}`}><BookOpen size={15}/> {resource.name}</Link>}
        </div>
        {weak.length > 0 && <div className="assistant-weak"><h3>{t('Needs attention')}</h3><div className="actions">{weak.slice(0, 3).map((concept) =>
          <Link className="text-link" to={`/app/map?subject=${concept.subjectId}&concept=${concept.id}`} key={concept.id}>{concept.name} <ArrowUpRight size={13}/></Link>)}</div></div>}
      </Panel>
      <Panel title={t('Upcoming assessments')}>{deadlines.length ? <div className="rows">{deadlines.slice(0, 4).map((task) => <Link to={`/app/planner?date=${task.date}`} className="row" key={task.id}><strong>{task.title}</strong><Pill tone="amber">{displayDay(task.date)}</Pill></Link>)}</div> : <Empty title={t('No upcoming deadlines')}/>}</Panel>
      </div>
    </div>
  </div>
}
