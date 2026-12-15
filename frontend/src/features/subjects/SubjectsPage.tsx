import { FileText, Pencil, Plus, Trash2 } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Empty, Modal, PageHeading, Panel, Pill, Progress } from '../../components/ui'
import { SubjectGlyph } from '../../components/SubjectGlyph'
import { prerequisiteChoices } from '../../domain/conceptGraph'
import { average, newId } from '../../domain/learning'
import type { Concept, Subject } from '../../domain/models'
import { backendMode, http } from '../../services/http'

export default function SubjectsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const [params, setParams] = useSearchParams()
  const subject = workspace.subjects.find((item) => item.id === params.get('subject')) ?? workspace.subjects[0]
  const [editor, setEditor] = useState<'subject' | 'concept' | 'delete' | 'deleteConcept' | 'question'>()
  const [pending, setPending] = useState(false)
  const [creating, setCreating] = useState(false)
  const [currentConcept, setCurrentConcept] = useState<Concept>()
  const concepts = workspace.concepts.filter((item) => item.subjectId === subject?.id)
  const topics = [...new Set(concepts.map((item) => item.topic))]
  const documents = workspace.documents.filter((item) => item.subjectId === subject?.id)

  async function saveSubject(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const name = String(form.get('name')).trim()
    if (!name) return
    const item: Subject = { id: creating ? newId() : subject.id, name, description: String(form.get('description')).trim(), color: String(form.get('color')) }
    if (backendMode) {
      await run(async () => {
        const saved = await http.saveSubject(item, creating ? undefined : subject.id)
        setParams({ subject: saved.id })
      }, 'Subject saved.')
      return
    }
    update((current) => ({ ...current, subjects: creating ? [...current.subjects, item] : current.subjects.map((entry) => entry.id === item.id ? item : entry) }))
    setParams({ subject: item.id })
    setEditor(undefined)
    notify('Subject saved.')
  }
  async function saveConcept(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const name = String(form.get('name')).trim()
    const topic = String(form.get('topic')).trim()
    const summary = String(form.get('summary')).trim()
    if (!name || !topic || !summary || !subject) return
    const allowed = prerequisiteChoices(concepts, currentConcept?.id)
    const prerequisites = form.getAll('prerequisite').map(String).filter((id) => allowed.some((concept) => concept.id === id))
    const item: Concept = { id: currentConcept?.id ?? newId(), subjectId: subject.id, name, topic, summary, mastery: currentConcept?.mastery ?? 0, prerequisites }
    if (backendMode) {
      await run(() => http.saveConcept(subject.id, item, currentConcept?.id), 'Concept saved.')
      return
    }
    update((current) => ({ ...current, concepts: currentConcept ? current.concepts.map((entry) => entry.id === item.id ? item : entry) : [...current.concepts, item] }))
    setEditor(undefined)
    notify('Concept saved.')
  }
  async function remove() {
    if (backendMode) {
      await run(editor === 'deleteConcept' && currentConcept ? () => http.deleteConcept(subject.id, currentConcept.id)
        : async () => { await http.deleteSubject(subject.id); setParams({}) }, 'Removed from your workspace.')
      return
    }
    const ids = new Set(editor === 'deleteConcept' ? [currentConcept?.id] : concepts.map((item) => item.id))
    update((current) => ({
      ...current,
      subjects: editor === 'delete' ? current.subjects.filter((item) => item.id !== subject.id) : current.subjects,
      concepts: current.concepts.filter((item) => !ids.has(item.id)).map((item) => ({ ...item, prerequisites: item.prerequisites.filter((id) => !ids.has(id)) })),
      documents: current.documents.filter((item) => editor !== 'delete' || item.subjectId !== subject.id).map((item) => ({ ...item, conceptIds: item.conceptIds.filter((id) => !ids.has(id)) })),
      tasks: current.tasks.filter((item) => !ids.has(item.conceptId) || !item.conceptId),
      assessments: editor === 'delete' ? current.assessments.filter((item) => item.subjectId !== subject.id) : current.assessments,
      study: editor === 'delete' ? current.study.map((item) => item.subjectId === subject.id ? { ...item, subjectId: undefined } : item) : current.study,
    }))
    if (editor === 'delete') setParams({})
    setEditor(undefined)
    notify('Removed from your workspace.')
  }
  async function run(action: () => Promise<unknown>, message: string) {
    if (pending) return
    setPending(true)
    try {
      await action()
      await useApp.getState().refresh()
      setEditor(undefined)
      notify(message)
    } catch (error) { notifyApiError(error) }
    finally { setPending(false) }
  }
  function saveQuestion(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    if (!currentConcept || !subject) return
    void run(() => http.question(subject.id, {
      conceptId: currentConcept.id, prompt: String(form.get('prompt')), difficulty: String(form.get('difficulty')),
      options: [String(form.get('first')), String(form.get('second'))], correctOption: Number(form.get('correct')),
      explanation: String(form.get('explanation')),
    }), 'Question added to the private bank.')
  }
  return <>
    <PageHeading title={t('My Subjects')} description={t('Keep topics, study materials and practice organized by subject.')} actions={<Button variant="primary" onClick={() => { setCreating(true); setEditor('subject') }}><Plus size={17} /> {t('New subject')}</Button>} />
    {backendMode && <Panel title={t('Subject templates')} subtitle={t('Copy an original question bank and concepts into your private workspace.')}><div className="actions">{[['cs', 'Computer Science'], ['math', 'Mathematics'], ['english', 'English'], ['physics', 'Physics']].map(([key, name]) =>
      <Button key={key} size="small" disabled={pending} onClick={() => void run(async () => {
        const copied = await http.copyTemplate(key); setParams({ subject: copied.id })
      }, 'Template opened.')}>{t('Copy')} {name}</Button>)}</div></Panel>}
    <div className="subject-grid">{workspace.subjects.map((item) => {
      const measured = workspace.concepts.filter((concept) => concept.subjectId === item.id && concept.evidenceCount !== 0)
      const mastery = average(measured.map((concept) => concept.mastery))
      return <button className={`panel subject-tile tone-${item.color}`} type="button" key={item.id} aria-pressed={item.id === subject?.id} onClick={() => setParams({ subject: item.id })}>
        <div className="between"><SubjectGlyph tone={item.color}/><Pill tone={item.color}>{measured.length ? `${mastery}%` : t('Not assessed')}</Pill></div><strong>{item.name}</strong><span>{item.description}</span>{measured.length > 0 && <Progress value={mastery} label={`${item.name} mastery`} tone={item.color}/>}
      </button>
    })}</div>
    {subject ? <div className="split-layout">
      <Panel title={subject.name} subtitle={subject.description} action={<div className="actions"><Button size="icon" aria-label={t('Edit subject')} onClick={() => { setCreating(false); setEditor('subject') }}><Pencil size={16} /></Button><Button size="icon" aria-label={t('Delete subject')} onClick={() => setEditor('delete')}><Trash2 size={16} /></Button></div>}>
        <div className="actions"><Button variant="primary" asChild><Link to={`/app/exams?subject=${subject.id}`}>{t('Open diagnostic')}</Link></Button><Button asChild><Link to={`/app/exams?subject=${subject.id}&mode=practice`}>{t('Start practice')}</Link></Button><Button onClick={() => { setCurrentConcept(undefined); setEditor('concept') }}><Plus size={16} /> {t('Add concept')}</Button></div>
        {!topics.length && <Empty title={t('No topics yet')} description={t('Add a concept and assign it a topic.')} />}
        {topics.map((topic) => <div className="schedule-day" key={topic}><h3>{topic}</h3>{concepts.filter((item) => item.topic === topic).map((item) => <div className="row" key={item.id}><div><strong>{item.name}</strong><p>{item.evidenceCount === 0 ? t('Not assessed') : `${item.mastery}% mastery`}</p></div><div className="actions">{backendMode && <Button size="small" onClick={() => { setCurrentConcept(item); setEditor('question') }}>{t('Add question')}</Button>}<Button size="icon" variant="ghost" aria-label={`Edit ${item.name}`} onClick={() => { setCurrentConcept(item); setEditor('concept') }}><Pencil size={15} /></Button><Button size="icon" variant="ghost" aria-label={`Delete ${item.name}`} onClick={() => { setCurrentConcept(item); setEditor('deleteConcept') }}><Trash2 size={15} /></Button></div></div>)}</div>)}
      </Panel>
      <Panel title={t('Associated documents')}>{documents.length ? <div className="rows">{documents.map((item) => <Link className="row" key={item.id} to={`/app/documents?document=${item.id}`}><span className="row-label"><FileText size={18} />{item.name}</span><Pill>{item.kind}</Pill></Link>)}</div> : <Empty title={t('No linked documents')} action={<Button asChild><Link to={`/app/documents?subject=${subject.id}`}>{t('Open library')}</Link></Button>} />}</Panel>
    </div> : <Panel><Empty title={t('Create your first subject')} /></Panel>}
    <Modal open={!!editor} onOpenChange={(open) => { if (!open && !pending) setEditor(undefined) }} title={editor === 'subject' ? (creating ? t('New subject') : t('Edit subject')) : editor === 'concept' ? (currentConcept ? t('Edit concept') : t('Add concept')) : editor === 'question' ? t('Add assessment question') : t('Confirm deletion')} description={editor?.startsWith('delete') ? t('This removes records from your workspace.') : backendMode ? t('Changes are saved to your private workspace.') : t('Use fictional learning materials for the demo.')}>
      {editor === 'subject' && <form className="form-stack" onSubmit={saveSubject}>
        <label>{t('Subject name')}<input name="name" required maxLength={45} defaultValue={creating ? '' : subject?.name} /></label><label>{t('Description')}<textarea name="description" maxLength={130} defaultValue={creating ? '' : subject?.description} /></label>
        <label>{t('Color')}<select name="color" defaultValue={creating ? 'violet' : subject?.color}><option value="violet">{t('Violet')}</option><option value="blue">{t('Blue')}</option><option value="rose">{t('Rose')}</option><option value="amber">{t('Amber')}</option></select></label><Button type="submit" variant="primary" disabled={pending}>{t('Save subject')}</Button>
      </form>}
      {editor === 'concept' && <form className="form-stack" onSubmit={saveConcept}><label>{t('Concept name')}<input name="name" maxLength={55} required defaultValue={currentConcept?.name} /></label><label>{t('Topic')}<input name="topic" required maxLength={55} defaultValue={currentConcept?.topic} list="existing-topics" /></label><datalist id="existing-topics">{topics.map((topic) => <option key={topic} value={topic} />)}</datalist><label>{t('Summary')}<textarea name="summary" required maxLength={320} defaultValue={currentConcept?.summary} /></label>
        {prerequisiteChoices(concepts, currentConcept?.id).length > 0 && <fieldset className="stack compact"><legend>{t('Prerequisites')}</legend>{prerequisiteChoices(concepts, currentConcept?.id).map((item) => <label className="checkbox-row" key={item.id}><input type="checkbox" name="prerequisite" value={item.id} defaultChecked={currentConcept?.prerequisites.includes(item.id)} />{item.name}</label>)}</fieldset>}
        <Button type="submit" variant="primary" disabled={pending}>{t('Save concept')}</Button></form>}
      {editor === 'question' && <form className="form-stack" onSubmit={saveQuestion}>
        <label>{t('Question')}<textarea name="prompt" required maxLength={500} /></label>
        <label>{t('Option one')}<input name="first" required maxLength={180} /></label><label>{t('Option two')}<input name="second" required maxLength={180} /></label>
        <label>{t('Correct option')}<select name="correct"><option value="0">{t('Option one')}</option><option value="1">{t('Option two')}</option></select></label>
        <label>{t('Difficulty')}<select name="difficulty" defaultValue="standard"><option value="intro">{t('Introductory')}</option><option value="standard">{t('Standard')}</option><option value="challenge">{t('Challenge')}</option></select></label>
        <label>{t('Explanation')}<textarea name="explanation" required maxLength={1200} /></label><Button type="submit" variant="primary" disabled={pending}>{t('Save question')}</Button>
      </form>}
      {editor?.startsWith('delete') && <div className="actions"><Button variant="danger" disabled={pending} onClick={() => void remove()}>{t('Delete')} {editor === 'deleteConcept' ? 'concept' : 'subject'}</Button><Button disabled={pending} onClick={() => setEditor(undefined)}>{t('Cancel')}</Button></div>}
    </Modal>
  </>
}
