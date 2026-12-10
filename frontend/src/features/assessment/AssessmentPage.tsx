import { useQuery } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, CheckCircle2, CircleHelp, ClipboardList, Map, XCircle } from 'lucide-react'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useApp, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, PageHeading, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import { completeAssessment, newId, nextQuestion, now, score } from '../../domain/learning'
import type { Answer, AssessmentMode, Difficulty, Question } from '../../domain/models'
import { assessmentGateway } from '../../services/mock'

type Attempt = { id: string; items: Question[]; answers: Answer[]; choices: number[]; index: number; limit: number; finished: boolean }

export default function AssessmentPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const update = useApp((state) => state.update)
  const notify = useApp((state) => state.notify)
  const [params] = useSearchParams()
  const [subjectId, setSubject] = useState(() => workspace.subjects.find((subject) => subject.id === params.get('subject'))?.id ?? workspace.subjects[0]?.id ?? '')
  const [conceptId, setConcept] = useState(() => params.get('concept') ?? '')
  const [mode, setMode] = useState<AssessmentMode>(params.get('mode') === 'practice' ? 'practice' : 'diagnostic')
  const [difficulty, setDifficulty] = useState<Difficulty>('standard')
  const [documentId, setDocument] = useState(params.get('document') ?? '')
  const [attempt, setAttempt] = useState<Attempt>()
  const [choice, setChoice] = useState<number>()
  const bank = useQuery({
    queryKey: ['questions', subjectId, conceptId],
    queryFn: () => assessmentGateway.load(subjectId, conceptId || undefined),
    enabled: !!subjectId,
  })
  const document = mode === 'practice' && !conceptId ? workspace.documents.find((item) => item.id === documentId && item.subjectId === subjectId && item.status === 'ready') : undefined
  const available = (bank.data ?? []).filter((item) =>
    workspace.concepts.some((concept) => concept.id === item.conceptId) && (!document || document.conceptIds.includes(item.conceptId)))

  function start() {
    const first = nextQuestion(available, [], difficulty)
    if (!first) return
    setChoice(undefined)
    setAttempt({ id: newId(), items: [first], answers: [], choices: [], index: 0, limit: Math.min(available.length, conceptId ? 3 : 5), finished: false })
  }

  const question = attempt?.items[attempt.index]
  const reviewed = attempt ? attempt.answers[attempt.index] : undefined
  const result = attempt && workspace.assessments.find((entry) => entry.id === attempt.id)
  function submitAnswer() {
    if (!attempt || !question || reviewed || choice === undefined) return
    setAttempt({
      ...attempt,
      answers: [...attempt.answers, { questionId: question.id, conceptId: question.conceptId, correct: choice === question.correct }],
      choices: [...attempt.choices, choice],
    })
  }
  function advance() {
    if (!attempt || !reviewed) return
    if (attempt.index + 1 < attempt.items.length) {
      setAttempt({ ...attempt, index: attempt.index + 1 })
      return
    }
    if (attempt.answers.length === attempt.limit) {
      const at = now()
      update((current) => completeAssessment(current, { id: attempt.id, subjectId, mode, answers: attempt.answers, at }))
      setAttempt({ ...attempt, finished: true })
      notify('Assessment saved. Your knowledge map and recommendations are updated.')
      return
    }
    const next = nextQuestion(available, attempt.answers, difficulty)
    if (!next) return
    setChoice(undefined)
    setAttempt({ ...attempt, items: [...attempt.items, next], index: attempt.index + 1 })
  }

  const retry = () => setAttempt(undefined)
  const insights = workspace.concepts.filter((concept) => result?.answers.some((answer) => answer.conceptId === concept.id))
    .sort((a, b) => a.mastery - b.mastery)
  return <>
    <PageHeading eyebrow="ASSESS & ADAPT" title={t('Adaptive Exams')} description={t('Find out what you know and what to work on next.')} />
    {attempt?.finished && result ? <>
      <Panel className="result-panel">
        <Pill tone="violet">{mode === 'diagnostic' ? 'Diagnostic complete' : 'Practice complete'}</Pill>
        <h2>{result.score}%</h2><p>{result.answers.filter((answer) => answer.correct).length} of {result.answers.length} correct. Your concept mastery has been updated.</p>
        <div className="actions">
          <Button asChild variant="primary"><Link to={`/app/map?subject=${subjectId}${insights[0] ? `&concept=${insights[0].id}` : ''}`}><Map size={17} /> View Knowledge Map</Link></Button>
          <Button asChild><Link to="/app/planner">Open Study Planner</Link></Button>
          <Button onClick={retry}>New assessment</Button>
        </div>
      </Panel>
      <Panel title="Concept-level performance" subtitle="Question accuracy and updated mastery are shown separately.">
        <div className="rows">{insights.map((concept) => <div className="row" key={concept.id}><div><strong>{concept.name}</strong><p>{score(result.answers.filter((answer) => answer.conceptId === concept.id))}% accuracy · {concept.mastery}% mastery</p></div><Button size="small" asChild><Link to={`/app/tutor?subject=${subjectId}&concept=${concept.id}`}>Review with tutor <ArrowRight size={14} /></Link></Button></div>)}</div>
      </Panel>
    </> : attempt && question ? <Panel className="assessment-card">
      <div className="between"><Pill tone="violet">Question {attempt.index + 1} of {attempt.limit}</Pill><Pill>{question.difficulty}</Pill></div>
      <Progress value={Math.round(attempt.answers.length / attempt.limit * 100)} label="Assessment progress" />
      <nav className="actions question-nav" aria-label="Question navigation">{attempt.items.map((item, index) => <Button key={item.id} size="small" aria-current={index === attempt.index ? 'step' : undefined} variant={index === attempt.index ? 'primary' : 'secondary'} onClick={() => { setChoice(undefined); setAttempt({ ...attempt, index }) }}>{index + 1}</Button>)}</nav>
      <fieldset><legend>{question.prompt}</legend>
        <div className="choice-list">{question.options.map((option, index) => <label className="choice" key={option} data-correct={reviewed && index === question.correct ? 'true' : undefined}>
          <input type="radio" name={question.id} checked={(reviewed ? attempt.choices[attempt.index] : choice) === index} disabled={!!reviewed} onChange={() => setChoice(index)} />{option}
        </label>)}</div>
      </fieldset>
      {reviewed && <div role="status" className={`explanation ${reviewed.correct ? 'good' : 'incorrect'}`}>{reviewed.correct ? <CheckCircle2 size={21} /> : <XCircle size={21} />}<div><strong>{reviewed.correct ? 'Correct' : 'Not quite'}</strong><p>{question.explanation}</p></div></div>}
      <div className="between"><Button variant="ghost" disabled={!attempt.index} onClick={() => { setChoice(undefined); setAttempt({ ...attempt, index: attempt.index - 1 }) }}><ArrowLeft size={16} /> Previous</Button>
        {reviewed ? <Button variant="primary" onClick={advance}>{t(attempt.index + 1 === attempt.limit ? 'See results' : 'Next question')} <ArrowRight size={16} /></Button> : <Button variant="primary" disabled={choice === undefined} onClick={submitAnswer}>{t('Submit answer')}</Button>}
      </div>
    </Panel> : <div className="split-layout">
      <Panel title="Set up an assessment" subtitle="Questions come from the local demo question bank.">
        <div className="form-stack">
          <label>{t('Subject')}<select value={subjectId} onChange={(event) => { setSubject(event.target.value); setConcept(''); setDocument('') }}><option value="" disabled>Select a subject</option>{workspace.subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}</select></label>
          <label>{t('Assessment type')}<select value={mode} onChange={(event) => { const next = event.target.value as AssessmentMode; setMode(next); if (next === 'diagnostic') { setConcept(''); setDocument('') } }}><option value="diagnostic">{t('Diagnostic assessment')}</option><option value="practice">{t('Focused practice')}</option></select></label>
          {mode === 'practice' && <label>{t('Concept')}<select value={conceptId} onChange={(event) => setConcept(event.target.value)}><option value="">All concepts</option>{workspace.concepts.filter((concept) => concept.subjectId === subjectId).map((concept) => <option value={concept.id} key={concept.id}>{concept.name}</option>)}</select></label>}
          {document && <Pill tone="violet">Demo quiz from {document.name}</Pill>}
          <label>{t('Starting difficulty')}<select value={difficulty} onChange={(event) => setDifficulty(event.target.value as Difficulty)}><option value="intro">Introductory</option><option value="standard">Standard</option><option value="challenge">Challenge</option></select></label>
          {bank.isFetching && <Skeleton label="Loading demo questions" />}
          {bank.isError && <ErrorState message="Couldn’t load demo questions." retry={() => void bank.refetch()} />}
          {!bank.isFetching && !bank.isError && !available.length && <Empty title="No demo questions for this selection" description="Choose another concept or subject with seeded questions." />}
          <Button variant="primary" disabled={!available.length || bank.isFetching} onClick={start}><ClipboardList size={17} /> {t(mode === 'diagnostic' ? 'Begin diagnostic' : 'Begin practice')} <ArrowRight size={17} /></Button>
        </div>
      </Panel>
      <Panel title="How it adapts"><div className="callout"><CircleHelp size={22} /><p>A correct answer raises the target difficulty; an incorrect one lowers it. The bank prioritizes untested concepts and falls back to the closest available difficulty.</p></div><p className="muted">You’ll get an explanation after each question. Finishing the assessment updates your map, planner recommendations and learning history.</p></Panel>
    </div>}
  </>
}
