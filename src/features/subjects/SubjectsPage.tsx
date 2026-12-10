import { BookOpen, FileText, Pencil, Plus, Trash2 } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useApp, useWorkspace } from '../../app/store'
import { Button, Empty, Modal, PageHeading, Panel, Pill, Progress } from '../../components/ui'
import { prerequisiteChoices } from '../../domain/conceptGraph'
import { average, newId } from '../../domain/learning'
import type { Concept, Subject } from '../../domain/models'

export default function SubjectsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const [params, setParams] = useSearchParams()
  const subject = workspace.subjects.find((item) => item.id === params.get('subject')) ?? workspace.subjects[0]
  const [editor, setEditor] = useState<'subject' | 'concept' | 'delete' | 'deleteConcept'>()
  const [creating, setCreating] = useState(false)
  const [currentConcept, setCurrentConcept] = useState<Concept>()
  const concepts = workspace.concepts.filter((item) => item.subjectId === subject?.id)
  const topics = [...new Set(concepts.map((item) => item.topic))]
  const documents = workspace.documents.filter((item) => item.subjectId === subject?.id)

  function saveSubject(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const name = String(form.get('name')).trim()
    if (!name) return
    const item: Subject = { id: creating ? newId() : subject.id, name, description: String(form.get('description')).trim(), color: String(form.get('color')) }
    update((current) => ({ ...current, subjects: creating ? [...current.subjects, item] : current.subjects.map((entry) => entry.id === item.id ? item : entry) }))
    setParams({ subject: item.id })
    setEditor(undefined)
    notify('Subject saved.')
  }
  function saveConcept(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const name = String(form.get('name')).trim()
    const topic = String(form.get('topic')).trim()
    const summary = String(form.get('summary')).trim()
    if (!name || !topic || !summary || !subject) return
    const allowed = prerequisiteChoices(concepts, currentConcept?.id)
    const prerequisites = form.getAll('prerequisite').map(String).filter((id) => allowed.some((concept) => concept.id === id))
    const item: Concept = { id: currentConcept?.id ?? newId(), subjectId: subject.id, name, topic, summary, mastery: currentConcept?.mastery ?? 0, prerequisites }
    update((current) => ({ ...current, concepts: currentConcept ? current.concepts.map((entry) => entry.id === item.id ? item : entry) : [...current.concepts, item] }))
    setEditor(undefined)
    notify('Concept saved.')
  }
  function remove() {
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
  return <>
    <PageHeading eyebrow="YOUR CURRICULUM" title={t('My Subjects')} description="Keep topics, study materials and practice organized by subject." actions={<Button variant="primary" onClick={() => { setCreating(true); setEditor('subject') }}><Plus size={17} /> New subject</Button>} />
    <div className="subject-grid">{workspace.subjects.map((item) => {
      const mastery = average(workspace.concepts.filter((concept) => concept.subjectId === item.id).map((concept) => concept.mastery))
      return <button className="panel subject-tile" type="button" key={item.id} aria-pressed={item.id === subject?.id} onClick={() => setParams({ subject: item.id })}>
        <div className="between"><span className={`icon-box tone-${item.color}`}><BookOpen size={18} /></span><Pill tone={item.color}>{mastery}%</Pill></div><strong>{item.name}</strong><span>{item.description}</span><Progress value={mastery} label={`${item.name} mastery`} tone={item.color} />
      </button>
    })}</div>
    {subject ? <div className="split-layout">
      <Panel title={subject.name} subtitle={subject.description} action={<div className="actions"><Button size="icon" aria-label="Edit subject" onClick={() => { setCreating(false); setEditor('subject') }}><Pencil size={16} /></Button><Button size="icon" aria-label="Delete subject" onClick={() => setEditor('delete')}><Trash2 size={16} /></Button></div>}>
        <div className="actions"><Button variant="primary" asChild><Link to={`/app/exams?subject=${subject.id}`}>Open diagnostic</Link></Button><Button asChild><Link to={`/app/exams?subject=${subject.id}&mode=practice`}>Start practice</Link></Button><Button onClick={() => { setCurrentConcept(undefined); setEditor('concept') }}><Plus size={16} /> Add concept</Button></div>
        {!topics.length && <Empty title="No topics yet" description="Add a concept and assign it a topic." />}
        {topics.map((topic) => <div className="schedule-day" key={topic}><h3>{topic}</h3>{concepts.filter((item) => item.topic === topic).map((item) => <div className="row" key={item.id}><div><strong>{item.name}</strong><p>{item.mastery}% mastery</p></div><div className="actions"><Button size="icon" variant="ghost" aria-label={`Edit ${item.name}`} onClick={() => { setCurrentConcept(item); setEditor('concept') }}><Pencil size={15} /></Button><Button size="icon" variant="ghost" aria-label={`Delete ${item.name}`} onClick={() => { setCurrentConcept(item); setEditor('deleteConcept') }}><Trash2 size={15} /></Button></div></div>)}</div>)}
      </Panel>
      <Panel title="Associated documents">{documents.length ? <div className="rows">{documents.map((item) => <Link className="row" key={item.id} to={`/app/documents?document=${item.id}`}><span className="row-label"><FileText size={18} />{item.name}</span><Pill>{item.kind}</Pill></Link>)}</div> : <Empty title="No linked documents" action={<Button asChild><Link to={`/app/documents?subject=${subject.id}`}>Open library</Link></Button>} />}</Panel>
    </div> : <Panel><Empty title="Create your first subject" /></Panel>}
    <Modal open={!!editor} onOpenChange={(open) => { if (!open) setEditor(undefined) }} title={editor === 'subject' ? (creating ? 'New subject' : 'Edit subject') : editor === 'concept' ? (currentConcept ? 'Edit concept' : 'Add concept') : 'Confirm deletion'} description={editor?.startsWith('delete') ? 'This removes linked records from this local demo workspace.' : 'Use fictional learning materials for the demo.'}>
      {editor === 'subject' && <form className="form-stack" onSubmit={saveSubject}>
        <label>Subject name<input name="name" required maxLength={45} defaultValue={creating ? '' : subject?.name} /></label><label>Description<textarea name="description" maxLength={130} defaultValue={creating ? '' : subject?.description} /></label>
        <label>Color<select name="color" defaultValue={creating ? 'violet' : subject?.color}><option value="violet">Violet</option><option value="blue">Blue</option><option value="rose">Rose</option><option value="amber">Amber</option></select></label><Button type="submit" variant="primary">Save subject</Button>
      </form>}
      {editor === 'concept' && <form className="form-stack" onSubmit={saveConcept}><label>Concept name<input name="name" maxLength={55} required defaultValue={currentConcept?.name} /></label><label>Topic<input name="topic" required maxLength={55} defaultValue={currentConcept?.topic} list="existing-topics" /></label><datalist id="existing-topics">{topics.map((topic) => <option key={topic} value={topic} />)}</datalist><label>Summary<textarea name="summary" required maxLength={320} defaultValue={currentConcept?.summary} /></label>
        {prerequisiteChoices(concepts, currentConcept?.id).length > 0 && <fieldset className="stack compact"><legend>Prerequisites</legend>{prerequisiteChoices(concepts, currentConcept?.id).map((item) => <label className="checkbox-row" key={item.id}><input type="checkbox" name="prerequisite" value={item.id} defaultChecked={currentConcept?.prerequisites.includes(item.id)} />{item.name}</label>)}</fieldset>}
        <Button type="submit" variant="primary">Save concept</Button></form>}
      {editor?.startsWith('delete') && <div className="actions"><Button variant="danger" onClick={remove}>Delete {editor === 'deleteConcept' ? 'concept' : 'subject'}</Button><Button onClick={() => setEditor(undefined)}>Cancel</Button></div>}
    </Modal>
  </>
}
