import { CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useWorkspace } from '../../app/store'
import { Empty, ErrorState, PageHeading, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import { displayDay } from '../../domain/learning'
import { learningMetrics } from '../../domain/metrics'
import { StudyChart } from '../../components/StudyChart'
import { backendMode, http } from '../../services/http'

function PercentTrend({ points, label, animate }: { points: { date: string; value: number }[]; label: string; animate: boolean }) {
  return <div className="chart" role="group" aria-label={label}>
    <ResponsiveContainer width="100%" height="100%" minWidth={0}>
      <LineChart data={points} accessibilityLayer margin={{ top: 12, right: 18, left: -19, bottom: 0 }}>
        <CartesianGrid vertical={false} stroke="var(--border)" strokeDasharray="4 5"/>
        <XAxis dataKey="date" axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 11 }} tickFormatter={(value: string) => displayDay(value)}/>
        <YAxis domain={[0, 100]} axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 11 }}/>
        <Tooltip labelFormatter={(value) => displayDay(String(value))} contentStyle={{ background: 'var(--surface)', borderColor: 'var(--border)', color: 'var(--text)', borderRadius: 8 }} itemStyle={{ color: 'var(--text)' }}/>
        <Line name={label} dataKey="value" stroke="var(--chart)" strokeWidth={2.5} isAnimationActive={animate} dot={{ r: 3.5, fill: 'var(--surface)' }}/>
      </LineChart>
    </ResponsiveContainer>
  </div>
}

export default function AnalyticsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const metrics = learningMetrics(workspace)
  const [selectedSubject, setSelectedSubject] = useState('')
  const server = useQuery({ queryKey: ['analytics', workspace.assessments[0]?.id, workspace.study[0]?.id, workspace.preferences.timeZone],
    enabled: backendMode, queryFn: http.analytics })
  if (backendMode && server.isPending) return <Skeleton label={t('Loading analytics')} />
  if (server.isError) return <ErrorState message={t('Could not load your analytics.')} retry={() => void server.refetch()} />
  const trend = server.data?.masteryTrend.map((point) => ({ date: point.at, value: point.mastery }))
    ?? metrics.trend.map((point) => ({ date: point.date, value: point.mastery }))
  const assessments = workspace.assessments.filter((item) => !selectedSubject || item.subjectId === selectedSubject)
  const performance = assessments.slice(0, 12).reverse().map((item) => ({ date: item.at, value: item.score }))
  const studySeries = server.data?.studyByDay.slice(-7) ?? metrics.studySeries
  const studyMinutes = studySeries.reduce((sum, entry) => sum + entry.minutes, 0)
  const previous = server.data?.studyByDay.slice(0, -7).reduce((sum, entry) => sum + entry.minutes, 0) ?? metrics.previousMinutes
  const animate = !workspace.preferences.motion && !window.matchMedia('(prefers-reduced-motion: reduce)').matches
  return <>
    <PageHeading title={t('Learning Analytics')} description={t('Understand how your practice, time and concept mastery change.')} />
    <div className="overview-grid">
      <Panel title={t('Mastery trend')} subtitle={t('Average concept mastery at each completed assessment')}>
        {trend.length ? <PercentTrend points={trend} label={t('Subject mastery')} animate={animate}/> : <Empty title={t('Complete an assessment to see trends')}/>}
      </Panel>
      <Panel title={t('Study time')} subtitle={t('{{current}} minutes this week · {{previous}} minutes the prior week', { current: studyMinutes, previous })}><StudyChart series={studySeries} animate={animate} /></Panel>
      <Panel title={t('Assessment performance')} subtitle={t('Scores from your 12 most recent assessments')}
        action={<label><span className="sr-only">{t('Filter assessments by subject')}</span><select value={selectedSubject} onChange={(event) => setSelectedSubject(event.target.value)}>
          <option value="">{t('All subjects')}</option>{workspace.subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}
        </select></label>}>
        {performance.length ? <PercentTrend points={performance} label={t('Assessment performance')} animate={animate}/> : <Empty title={t('No assessments yet')}/>}
      </Panel>
      <Panel title={t('Assessment history')}>{assessments.length ? <div className="rows">{assessments.map((assessment) => <div className="row" key={assessment.id}><div><strong>{workspace.subjects.find((subject) => subject.id === assessment.subjectId)?.name} · {t(assessment.mode === 'diagnostic' ? 'Diagnostic' : 'Practice')}</strong><p>{displayDay(assessment.at)} · {t('{{correct}}/{{total}} correct', { correct: assessment.answers.filter((answer) => answer.correct).length, total: assessment.answers.length })}</p></div><Pill tone="violet">{assessment.score}%</Pill></div>)}</div> : <Empty title={t('No assessments yet')} />}</Panel>
      <Panel title={t('Subject performance')}>{metrics.subjects.length ? <div className="stack">{metrics.subjects.map((subject) => <div key={subject.id}><div className="between"><strong>{subject.name}</strong><span>{subject.assessed ? `${subject.mastery}%` : t('Not assessed')}</span></div>{subject.assessed > 0 && <Progress value={subject.mastery} label={subject.name} tone={subject.color}/>}</div>)}</div> : <Empty title={t('No subjects yet')} />}</Panel>
      <Panel title={t('Concept weaknesses')}>{metrics.weak.length ? <div className="rows">{metrics.weak.map((concept) => <div className="row" key={concept.id}><strong>{concept.name}</strong><Pill tone="weak">{t('{{value}}% mastery', { value: concept.mastery })}</Pill></div>)}</div> : <Empty title={t('No weak concepts')} />}</Panel>
      <Panel title={t('Learning activity')}>{metrics.activity.length ? <div className="rows">{metrics.activity.slice(0, 12).map((item) => <div key={item.id} className="row"><div><strong>{item.title}</strong><p>{displayDay(item.at)}</p></div><span>{item.detail}</span></div>)}</div> : <Empty title={t('No activity yet')} />}</Panel>
    </div>
  </>
}
