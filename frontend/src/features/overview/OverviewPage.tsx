import { Activity, ArrowDownRight, ArrowRight, ArrowUpRight, BookOpen, CalendarDays, CheckCircle2, Clock3, Code2, Compass, FlaskConical, GraduationCap, Sigma, Sparkles, Target } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, PageHeading, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import { displayDay } from '../../domain/learning'
import { learningMetrics } from '../../domain/metrics'
import { backendMode, http } from '../../services/http'

const subjectIcons = { cs: Code2, math: Sigma, english: BookOpen, physics: FlaskConical }
const duration = (minutes: number) => minutes >= 60 ? `${Math.floor(minutes / 60)}h ${minutes % 60}m` : `${minutes}m`

export function StudyChart({ series, animate }: { series: ReturnType<typeof learningMetrics>['studySeries']; animate: boolean }) {
  return <div className="chart" aria-label="Minutes studied each day for the last seven days">
    <ResponsiveContainer width="100%" height="100%" minWidth={0}><AreaChart data={series} margin={{ top: 8, right: 12, left: -23, bottom: 0 }} accessibilityLayer>
      <defs><linearGradient id="study-fill" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="var(--chart)" stopOpacity={0.25} /><stop offset="100%" stopColor="var(--chart)" stopOpacity={0.025} /></linearGradient></defs>
      <CartesianGrid vertical={false} stroke="var(--border)" strokeDasharray="4 5" />
      <XAxis dataKey="date" axisLine={false} tickLine={false} tickMargin={10} tick={{ fill: 'var(--muted)', fontSize: 12 }} tickFormatter={(date: string) => displayDay(date, { weekday: 'short' })} />
      <YAxis allowDecimals={false} axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 11 }} />
      <Tooltip labelFormatter={(value) => displayDay(String(value))} contentStyle={{ background: 'var(--surface)', borderColor: 'var(--border)', color: 'var(--text)', borderRadius: 8 }} itemStyle={{ color: 'var(--text)' }} />
      <Area name="Minutes" type="monotone" dataKey="minutes" stroke="var(--chart)" strokeWidth={2.5} fill="url(#study-fill)" isAnimationActive={animate} />
    </AreaChart></ResponsiveContainer>
  </div>
}

export default function OverviewPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const metrics = learningMetrics(workspace)
  const server = useQuery({
    queryKey: ['dashboard', workspace.assessments[0]?.id, workspace.study[0]?.id, workspace.tasks, workspace.concepts],
    enabled: backendMode, queryFn: http.dashboard,
  })
  if (backendMode && server.isPending) return <Skeleton label="Loading dashboard" />
  if (server.isError) return <ErrorState message="Could not load your dashboard." retry={() => void server.refetch()} />
  if (server.data) {
    metrics.weeklyMinutes = server.data.weeklyStudyMinutes
    metrics.dailyTasks = server.data.dailyTasks
    metrics.upcoming = server.data.upcomingAssessments
    metrics.mastered = server.data.masteredConcepts
  }
  const firstName = workspace.profile?.name.split(/\s/)[0] ?? 'Alex'
  const weak = metrics.weak[0]
  const next = metrics.upcoming[0]
  const difference = metrics.weeklyMinutes - metrics.previousMinutes
  const statItems = [
    { label: t('Subject mastery'), value: server.data ? server.data.mastery === null ? '—' : `${server.data.mastery}%` : `${metrics.mastery}%`, caption: server.data ? `${server.data.assessedConcepts} assessed concepts` : `Across ${metrics.subjects.length} subjects`, icon: Target, tone: 'violet' },
    { label: t('Study time'), value: duration(metrics.weeklyMinutes), caption: `${difference >= 0 ? '+' : '−'}${Math.abs(difference)} min vs. prior week`, icon: Clock3, tone: 'blue' },
    { label: t('Concepts mastered'), value: `${metrics.mastered} / ${workspace.concepts.length}`, caption: `Mastery of ${backendMode ? 85 : 75}% or higher`, icon: GraduationCap, tone: 'mastered' },
    { label: t('Upcoming assessments'), value: String(metrics.upcoming.length).padStart(2, '0'), caption: next ? `Next on ${displayDay(next.date)}` : 'No upcoming deadlines', icon: CalendarDays, tone: 'amber' },
  ]
  return <>
    <PageHeading eyebrow={t('Learning overview')} title={`${t('Welcome back')}, ${firstName}`} description={t('Your learning, at a glance.')} actions={<Button asChild><Link to="/app/planner"><CalendarDays size={16} /> {t('Open study plan')}</Link></Button>} />
    <section className="dashboard-hero">
      <div className="hero-copy"><span className="hero-tag"><Sparkles size={14} /> ADAPTIVE LEARNING</span><h2>Small steps. Real progress.</h2><p>Find what needs attention and turn it into your next focused study session.</p><Button variant="primary" asChild><Link to={`/app/exams${workspace.subjects.some((subject) => subject.id === 'cs') ? '?subject=cs' : ''}`}>{t('Start diagnostic')} <ArrowRight size={17} /></Link></Button></div>
      <svg className="dashboard-art" viewBox="0 0 510 220" fill="none" aria-hidden="true">
        <defs><pattern id="hero-dots" width="16" height="16" patternUnits="userSpaceOnUse"><circle cx="2" cy="2" r="1" fill="#a6a2ff" opacity=".23"/></pattern></defs>
        <path d="M35 0h475v220H35z" fill="url(#hero-dots)"/><circle cx="349" cy="110" r="140" stroke="#7778cc" opacity=".22"/><circle cx="349" cy="110" r="105" stroke="#7778cc" opacity=".3"/><circle cx="349" cy="110" r="70" stroke="#8584e2" opacity=".38"/><circle cx="349" cy="110" r="35" stroke="#8584e2" opacity=".5"/>
        <path d="M125 160h64l43-86h70l47 36 56-56h53M245 176h64l40-66 66 48h53" stroke="#8f8cff" strokeWidth="1.5" opacity=".8"/>
        <circle cx="189" cy="160" r="6" fill="#a9a0ff"/><circle cx="232" cy="74" r="8" fill="#302d63" stroke="#a9a0ff" strokeWidth="2"/><circle cx="309" cy="176" r="6" fill="#8175ff"/><circle cx="405" cy="54" r="7" fill="#8175ff"/><circle cx="415" cy="158" r="7" fill="#b8adff"/><circle cx="349" cy="110" r="18" fill="#8073fc" stroke="#ada4ff" strokeWidth="2"/><path d="m342 110 5 5 9-10" stroke="white" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"/>
      </svg>
    </section>
    <div className="stat-grid">{statItems.map(({ icon: Icon, ...item }) => <Panel className="stat-card" key={item.label}>
      <div className="between"><span className={`icon-box tone-${item.tone}`}><Icon size={19} /></span>{Icon === Clock3 && (difference < 0 ? <ArrowDownRight className="muted" size={17} /> : <ArrowUpRight className="muted" size={17} />)}</div>
      <p>{item.label}</p><strong>{item.value}</strong><small>{item.caption}</small>
    </Panel>)}</div>
    <div className="overview-grid">
      <Panel title={t('Study activity')} subtitle="Time spent learning across your workspace" action={<Pill>{t('Last 7 days')}</Pill>}>
        <StudyChart series={metrics.studySeries} animate={!workspace.preferences.motion && !window.matchMedia('(prefers-reduced-motion: reduce)').matches} />
        <div className="between chart-footer"><span><i /> Study minutes</span><Link to="/app/analytics" className="text-link">{t('View analytics')} <ArrowRight size={15} /></Link></div>
      </Panel>
      <Panel title={t('Subject mastery')} subtitle="Current understanding by subject" action={<Button asChild size="small" variant="ghost"><Link to="/app/subjects">{t('View all')} <ArrowRight size={14} /></Link></Button>}>
        {metrics.subjects.length ? <div className="subject-progress">{metrics.subjects.map((subject) => {
          const Icon = subjectIcons[subject.id as keyof typeof subjectIcons] ?? BookOpen
          return <Link key={subject.id} className="subject-progress-item" to={`/app/subjects?subject=${subject.id}`}><span className={`icon-box tone-${subject.color}`}><Icon size={17} /></span><div><div className="between"><strong>{subject.name}</strong><span>{backendMode && !subject.assessed ? 'Not assessed' : `${subject.mastery}%`}</span></div><Progress value={subject.mastery} label={`${subject.name} mastery`} tone={subject.color} /></div></Link>
        })}</div> : <Empty title="No subjects added yet" />}
      </Panel>
      <Panel title={t('Daily study plan')} subtitle={`${metrics.dailyTasks.filter((task) => task.done).length} of ${metrics.dailyTasks.length} tasks completed`} action={<Button asChild size="small" variant="ghost"><Link to="/app/planner">{t('View all')} <ArrowRight size={14} /></Link></Button>}>
        {metrics.dailyTasks.length ? <div className="rows">{metrics.dailyTasks.map((task) => <div className="row" key={task.id}><div className="row-label">{task.done ? <CheckCircle2 size={19} /> : <span className="open-circle" />}<div><strong>{task.title}</strong><p>{task.minutes} min</p></div></div><Pill tone={task.done ? 'mastered' : undefined}>{task.done ? 'Done' : task.priority}</Pill></div>)}</div> : <Empty title="No tasks today" />}
      </Panel>
      <Panel title={t('Needs attention')} subtitle="Concepts to revisit before moving on" action={<Button asChild size="small" variant="ghost"><Link to="/app/map">{t('Open knowledge map')} <ArrowRight size={14} /></Link></Button>}>
        {metrics.weak.length ? <div className="rows">{metrics.weak.slice(0, 4).map((concept) => <Link className="row" key={concept.id} to={`/app/map?subject=${concept.subjectId}&concept=${concept.id}`}><div><strong>{concept.name}</strong><p>{workspace.subjects.find((subject) => subject.id === concept.subjectId)?.name}</p></div><Pill tone="weak">{concept.mastery}% mastery</Pill></Link>)}</div> : <Empty title="No weak concepts at the moment" />}
      </Panel>
      <Panel title={t('Recent activity')}>{metrics.activity.length ? <div className="rows">{metrics.activity.slice(0, 5).map((item) => <div className="row" key={item.id}><div className="row-label"><span className="icon-box tone-violet"><Activity size={16} /></span><div><strong>{item.title}</strong><p>{displayDay(item.at)}</p></div></div><span className="muted">{item.detail}</span></div>)}</div> : <Empty title="No activity logged yet" />}</Panel>
      <div className="stack">
        <Panel title={t('Upcoming assessments')}>{metrics.upcoming.length ? <div className="rows">{metrics.upcoming.slice(0, 3).map((task) => <div className="row" key={task.id}><strong>{task.title}</strong><Pill>{displayDay(task.date)}</Pill></div>)}</div> : <Empty title="No upcoming assessments" />}</Panel>
        {weak && <Panel title={t('Your next step')}><div className="callout"><Compass size={20} /><p>Try a short practice session on <strong>{weak.name}</strong> to strengthen your foundation.</p></div><Button asChild><Link to={`/app/exams?subject=${weak.subjectId}&concept=${weak.id}&mode=practice`}>Practice {weak.name} <ArrowRight size={15} /></Link></Button></Panel>}
      </div>
    </div>
  </>
}
