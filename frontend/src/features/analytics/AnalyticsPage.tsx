import { CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { useTranslation } from 'react-i18next'
import { useWorkspace } from '../../app/store'
import { Empty, PageHeading, Panel, Pill, Progress } from '../../components/ui'
import { displayDay } from '../../domain/learning'
import { learningMetrics } from '../../domain/metrics'
import { StudyChart } from '../overview/OverviewPage'

export default function AnalyticsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const metrics = learningMetrics(workspace)
  const animate = !workspace.preferences.motion && !window.matchMedia('(prefers-reduced-motion: reduce)').matches
  return <>
    <PageHeading eyebrow="MEASURE WHAT MATTERS" title={t('Learning Analytics')} description="Understand how your practice, time and concept mastery change." />
    <div className="overview-grid">
      <Panel title="Mastery trend" subtitle="Average concept mastery at each completed assessment">
        {metrics.trend.length ? <div className="chart"><ResponsiveContainer width="100%" height="100%" minWidth={0}><LineChart data={metrics.trend} accessibilityLayer margin={{ top: 10, right: 15, left: -18, bottom: 0 }}>
          <CartesianGrid vertical={false} stroke="var(--border)" strokeDasharray="4 5" /><XAxis dataKey="date" axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 11 }} tickFormatter={(value: string) => displayDay(value)} /><YAxis domain={[0, 100]} axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 11 }} />
          <Tooltip labelFormatter={(value) => displayDay(String(value))} contentStyle={{ background: 'var(--surface)', borderColor: 'var(--border)', color: 'var(--text)' }} itemStyle={{ color: 'var(--text)' }} /><Line name="Mastery %" dataKey="mastery" stroke="var(--chart)" strokeWidth={2.5} isAnimationActive={animate} />
        </LineChart></ResponsiveContainer></div> : <Empty title="Complete an assessment to see trends" />}
      </Panel>
      <Panel title={t('Study time')} subtitle={`${metrics.weeklyMinutes} minutes this week · ${metrics.previousMinutes} minutes the prior week`}><StudyChart series={metrics.studySeries} animate={animate} /></Panel>
      <Panel title="Assessment history">{workspace.assessments.length ? <div className="rows">{workspace.assessments.map((assessment) => <div className="row" key={assessment.id}><div><strong>{workspace.subjects.find((subject) => subject.id === assessment.subjectId)?.name} {assessment.mode}</strong><p>{displayDay(assessment.at)} · {assessment.answers.filter((answer) => answer.correct).length}/{assessment.answers.length} correct</p></div><Pill tone="violet">{assessment.score}%</Pill></div>)}</div> : <Empty title="No assessments yet" />}</Panel>
      <Panel title="Subject performance">{metrics.subjects.length ? <div className="stack">{metrics.subjects.map((subject) => <div key={subject.id}><div className="between"><strong>{subject.name}</strong><span>{subject.mastery}%</span></div><Progress value={subject.mastery} label={subject.name} tone={subject.color} /></div>)}</div> : <Empty title="No subjects yet" />}</Panel>
      <Panel title="Concept weaknesses">{metrics.weak.length ? <div className="rows">{metrics.weak.map((concept) => <div className="row" key={concept.id}><strong>{concept.name}</strong><Pill tone="weak">{concept.mastery}% mastery</Pill></div>)}</div> : <Empty title="No weak concepts" />}</Panel>
      <Panel title={t('Learning activity')}>{metrics.activity.length ? <div className="rows">{metrics.activity.slice(0, 12).map((item) => <div key={item.id} className="row"><div><strong>{item.title}</strong><p>{displayDay(item.at)}</p></div><span>{item.detail}</span></div>)}</div> : <Empty title="No activity yet" />}</Panel>
    </div>
  </>
}
