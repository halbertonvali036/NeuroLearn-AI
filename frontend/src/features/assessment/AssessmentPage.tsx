import { useQuery } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, BookOpen, CheckCircle2, CircleHelp, ClipboardList, Map, Sparkles, XCircle } from 'lucide-react'
import { useRef, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, Modal, PageHeading, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import Mascot from '../../components/Mascot'
import { completeAssessment, newId, nextQuestion, now, score } from '../../domain/learning'
import type { Answer, Assessment, AssessmentMode, Difficulty, Question } from '../../domain/models'
import { assessmentGateway } from '../../services/mock'
import { backendMode, http } from '../../services/http'
import type { PublicQuestionDto, QuestionSourceReferenceDto } from '../../services/contracts'

type DisplayQuestion = PublicQuestionDto & Partial<Pick<Question, 'correct' | 'explanation'>> & { sourceReference?: QuestionSourceReferenceDto | null }
type Attempt = { id: string; items: DisplayQuestion[]; answers: Answer[]; choices: number[]; index: number; limit: number; finished: boolean; next?: PublicQuestionDto; result?: Assessment }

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
  const [busy, setBusy] = useState(false)
  const [generating, setGenerating] = useState(false)
  const [generateCount, setGenerateCount] = useState(5)
  const [generateDocumentId, setGenerateDocumentId] = useState('')
  const submission = useRef<{ id: string; choice: number }>()
  const bank = useQuery({
    queryKey: ['questions', subjectId, conceptId],
    queryFn: () => assessmentGateway.load(subjectId, conceptId || undefined),
    enabled: !backendMode && !!subjectId,
  })
  const document = mode === 'practice' && !conceptId ? workspace.documents.find((item) => item.id === documentId && item.subjectId === subjectId && item.status === 'ready') : undefined
  const available = (bank.data ?? []).filter((item) =>
    workspace.concepts.some((concept) => concept.id === item.conceptId) && (!document || document.conceptIds.includes(item.conceptId)))

  async function start() {
    if (backendMode) {
      if (busy) return
      setBusy(true)
      try {
        const result = await http.start({ subjectId, conceptId: conceptId || undefined, mode, difficulty })
        setChoice(undefined)
        submission.current = undefined
        setAttempt({ id: result.sessionId, items: [result.question], answers: [], choices: [], index: 0, limit: result.total, finished: false })
      } catch (error) { notifyApiError(error) }
      finally { setBusy(false) }
      return
    }
    const first = nextQuestion(available, [], difficulty)
    if (!first) return
    setChoice(undefined)
    setAttempt({ id: newId(), items: [first], answers: [], choices: [], index: 0, limit: Math.min(available.length, conceptId ? 3 : 5), finished: false })
  }

  async function generateQuestions(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!subjectId || !conceptId || busy) return
    setBusy(true)
    try {
      const result = await http.generateQuestions(subjectId, { conceptId, difficulty, documentId: generateDocumentId || undefined, count: generateCount })
      setGenerating(false)
      const generated = result.generated === 1 ? t('1 question generated.') : t('{{generated}} questions generated.', { generated: result.generated })
      notify(result.skipped ? `${generated} ${t('{{skipped}} skipped because they were invalid or duplicates.', { skipped: result.skipped })}` : generated)
    } catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
  }

  const question = attempt?.items[attempt.index]
  const reviewed = attempt ? attempt.answers[attempt.index] : undefined
  const result = attempt?.result ?? (attempt && workspace.assessments.find((entry) => entry.id === attempt.id))
  async function submitAnswer() {
    if (!attempt || !question || reviewed || choice === undefined) return
    if (backendMode) {
      if (busy) return
      const dispatch = submission.current ?? { id: newId(), choice }
      submission.current = dispatch
      setBusy(true)
      try {
        const response = await http.answer(attempt.id, question.id, dispatch.choice, dispatch.id)
        submission.current = undefined
        setAttempt({
          ...attempt, next: response.next, result: response.result,
          items: attempt.items.map((item) => item.id === question.id
            ? { ...item, correct: response.correctOptionIndex, explanation: response.explanation, sourceReference: response.sourceReference } : item),
          answers: [...attempt.answers, { questionId: question.id, conceptId: question.conceptId, correct: response.correct }],
          choices: [...attempt.choices, dispatch.choice],
        })
        if (response.result) await useApp.getState().refresh()
      } catch (error) { notifyApiError(error) }
      finally { setBusy(false) }
      return
    }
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
    if (backendMode) {
      if (attempt.result) {
        setAttempt({ ...attempt, finished: true })
        notify('Assessment saved. Your knowledge map and recommendations are updated.')
      } else if (attempt.next) {
        setChoice(undefined)
        setAttempt({ ...attempt, items: [...attempt.items, attempt.next], index: attempt.index + 1 })
      }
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
    <PageHeading title={t('Adaptive Exams')} description={t('Find out what you know and what to work on next.')} />
    {attempt?.finished && result ? <>
      <Panel className="result-panel">
        <div className="between"><div className="stack compact"><Pill tone="violet">{mode === 'diagnostic' ? t('Diagnostic complete') : t('Practice complete')}</Pill>
          <h2>{result.score}%</h2><p>{t('{{correct}} of {{total}} correct. Your concept mastery has been updated.', { correct: result.answers.filter((answer) => answer.correct).length, total: result.answers.length })}</p>
        </div><span className="result-mascot"><Mascot state="celebrating" paused={workspace.preferences.motion}/></span></div>
        <div className="actions">
          <Button asChild variant="primary"><Link to={`/app/map?subject=${subjectId}${insights[0] ? `&concept=${insights[0].id}` : ''}`}><Map size={17} /> {t('View Knowledge Map')}</Link></Button>
          <Button asChild><Link to="/app/planner">{t('Open Study Planner')}</Link></Button>
          <Button onClick={retry}>{t('New assessment')}</Button>
        </div>
      </Panel>
      <Panel title={t('Concept-level performance')} subtitle={t('Question accuracy and updated mastery are shown separately.')}>
        <div className="rows">{insights.map((concept) => <div className="row" key={concept.id}><div><strong>{concept.name}</strong><p>{t('{{accuracy}}% accuracy · {{mastery}}% mastery', { accuracy: score(result.answers.filter((answer) => answer.conceptId === concept.id)), mastery: concept.mastery })}</p></div><Button size="small" asChild><Link to={`/app/tutor?subject=${subjectId}&concept=${concept.id}`}>{t('Review with tutor')} <ArrowRight size={14} /></Link></Button></div>)}</div>
      </Panel>
    </> : attempt && question ? <Panel className="assessment-card">
       <div className="between"><Pill tone="violet">{t('Question {{position}} of {{total}}', { position: attempt.index + 1, total: attempt.limit })}</Pill><Pill>{t(question.difficulty === 'intro' ? 'Introductory' : question.difficulty === 'standard' ? 'Standard' : 'Challenge')}</Pill></div>
      <Progress value={Math.round(attempt.answers.length / attempt.limit * 100)} label={t('Assessment progress')} />
      <nav className="actions question-nav" aria-label={t('Question navigation')}>{attempt.items.map((item, index) => <Button key={item.id} size="small" aria-current={index === attempt.index ? 'step' : undefined} variant={index === attempt.index ? 'primary' : 'secondary'} onClick={() => { setChoice(undefined); setAttempt({ ...attempt, index }) }}>{index + 1}</Button>)}</nav>
      <fieldset><legend>{question.prompt}</legend>
        <div className="choice-list">{question.options.map((option, index) => <label className="choice" key={option} data-correct={reviewed && index === question.correct ? 'true' : undefined}>
          <input type="radio" name={question.id} checked={(reviewed ? attempt.choices[attempt.index] : choice) === index} disabled={!!reviewed || busy || !!submission.current} onChange={() => setChoice(index)} />{option}
        </label>)}</div>
      </fieldset>
      {reviewed && <div role="status" className={`explanation ${reviewed.correct ? 'good' : 'incorrect'}`}>{reviewed.correct ? <CheckCircle2 size={21} /> : <XCircle size={21} />}<div><strong>{reviewed.correct ? t('Correct') : t('Not quite')}</strong><p>{question.explanation}</p>
        {question.sourceReference && <Link className="citation" to={`/app/documents?document=${question.sourceReference.documentId}`}>
          <BookOpen size={15} /><span>{workspace.documents.find((doc) => doc.id === question.sourceReference!.documentId)?.name ?? 'Source document'} · {question.sourceReference.quote}</span></Link>}
      </div></div>}
      <div className="between"><Button variant="ghost" disabled={!attempt.index} onClick={() => { setChoice(undefined); setAttempt({ ...attempt, index: attempt.index - 1 }) }}><ArrowLeft size={16} /> {t('Previous')}</Button>
        {reviewed ? <Button variant="primary" disabled={busy} onClick={advance}>{t(attempt.index + 1 === attempt.limit || (backendMode && !!attempt.result && attempt.index === attempt.answers.length - 1) ? 'See results' : 'Next question')} <ArrowRight size={16} /></Button> : <Button variant="primary" disabled={choice === undefined || busy} onClick={() => void submitAnswer()}>{t('Submit answer')}</Button>}
      </div>
    </Panel> : <div className="split-layout">
      <Panel title={t('Set up an assessment')} subtitle={backendMode ? t('Questions and results are served by your private workspace.') : t('Questions come from the local demo question bank.')}>
        <div className="form-stack">
          <label>{t('Subject')}<select value={subjectId} onChange={(event) => { setSubject(event.target.value); setConcept(''); setDocument('') }}><option value="" disabled>{t('Select a subject')}</option>{workspace.subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}</select></label>
          <label>{t('Assessment type')}<select value={mode} onChange={(event) => { const next = event.target.value as AssessmentMode; setMode(next); if (next === 'diagnostic') { setConcept(''); setDocument('') } }}><option value="diagnostic">{t('Diagnostic assessment')}</option><option value="practice">{t('Focused practice')}</option></select></label>
          {mode === 'practice' && <label>{t('Concept')}<select value={conceptId} onChange={(event) => setConcept(event.target.value)}><option value="">{t('All concepts')}</option>{workspace.concepts.filter((concept) => concept.subjectId === subjectId).map((concept) => <option value={concept.id} key={concept.id}>{concept.name}</option>)}</select></label>}
           {document && <Pill tone="violet">{t('Demo quiz from {{document}}', { document: document.name })}</Pill>}
          <label>{t('Starting difficulty')}<select value={difficulty} onChange={(event) => setDifficulty(event.target.value as Difficulty)}><option value="intro">{t('Introductory')}</option><option value="standard">{t('Standard')}</option><option value="challenge">{t('Challenge')}</option></select></label>
          {bank.isFetching && <Skeleton label={t('Loading demo questions')} />}
          {bank.isError && <ErrorState message={t('Couldn’t load demo questions.')} retry={() => void bank.refetch()} />}
          {!backendMode && !bank.isFetching && !bank.isError && !available.length && <Empty title={t('No demo questions for this selection')} description={t('Choose another concept or subject with seeded questions.')} />}
          <Button variant="primary" disabled={busy || !subjectId || (!backendMode && (!available.length || bank.isFetching))} onClick={() => void start()}><ClipboardList size={17} /> {t(mode === 'diagnostic' ? 'Begin diagnostic' : 'Begin practice')} <ArrowRight size={17} /></Button>
          {backendMode && mode === 'practice' && conceptId && <Button disabled={busy} onClick={() => setGenerating(true)}><Sparkles size={16} /> {t('Generate questions with AI')}</Button>}
        </div>
      </Panel>
      <Panel title={t('How it adapts')}><div className="callout"><CircleHelp size={22} /><p>{backendMode ? t('Two consecutive correct or incorrect answers nudge the target difficulty up or down. Questions prioritize prerequisites and concept coverage.') : t('A correct answer raises the target difficulty; an incorrect one lowers it. The bank prioritizes untested concepts and falls back to the closest available difficulty.')}</p></div><p className="muted">{t('You’ll get an explanation after each question. Finishing the assessment updates your map, planner recommendations and learning history.')}</p></Panel>
    </div>}
    <Modal open={generating} onOpenChange={setGenerating} title={t('Generate questions with AI')} description={t("New questions are added to this concept's question bank immediately - malformed or duplicate questions are skipped automatically.")}>
      <form className="form-stack" onSubmit={generateQuestions}>
        <label>{t('How many questions?')}<input type="number" min={1} max={20} value={generateCount} onChange={(event) => setGenerateCount(Math.min(20, Math.max(1, Number(event.target.value) || 1)))} /></label>
        <label>{t('Ground in a document (optional)')}<select value={generateDocumentId} onChange={(event) => setGenerateDocumentId(event.target.value)}>
          <option value="">{t('No document')}</option>
          {workspace.documents.filter((doc) => doc.subjectId === subjectId && doc.status === 'ready').map((doc) => <option key={doc.id} value={doc.id}>{doc.name}</option>)}
        </select></label>
        <Button type="submit" variant="primary" disabled={busy}>{t('Generate')}</Button>
      </form>
    </Modal>
  </>
}
