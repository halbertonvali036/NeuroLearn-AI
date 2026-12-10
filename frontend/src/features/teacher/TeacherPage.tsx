import { ClipboardList, FileText, GraduationCap } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Button, Empty, PageHeading, Panel, Pill, Progress } from '../../components/ui'
import { classroom } from '../../data/fixtures'
import { average, displayDay, newId } from '../../domain/learning'

export default function TeacherPage() {
  const { t } = useTranslation()
  const [assessments, setAssessments] = useState<{ id: string; title: string; date: string }[]>([])
  const [materials, setMaterials] = useState<{ id: string; title: string; notes: string }[]>([])
  const weaknesses = Object.entries(classroom.students.reduce<Record<string, number>>((counts, student) => ({ ...counts, [student.concept]: (counts[student.concept] ?? 0) + 1 }), {})).sort((a, b) => b[1] - a[1])
  function addAssessment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const title = String(form.get('title')).trim()
    if (!title) return
    setAssessments([...assessments, { id: newId(), title, date: String(form.get('date')) }])
    event.currentTarget.reset()
  }
  function addMaterial(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const title = String(form.get('title')).trim()
    const notes = String(form.get('notes')).trim()
    if (!title || !notes) return
    setMaterials([...materials, { id: newId(), title, notes }])
    event.currentTarget.reset()
  }
  return <>
    <PageHeading eyebrow="FICTIONAL CLASSROOM · SESSION DEMO" title={t('Teacher Portal')} description={classroom.title} actions={<Button asChild><Link to="/app">Student workspace</Link></Button>} />
    <div className="overview-grid">
      <Panel title="Student progress" action={<Pill tone="violet"><GraduationCap size={15} /> {average(classroom.students.map((student) => student.mastery))}% class average</Pill>}>
        <div className="rows">{classroom.students.map((student) => <div className="row" key={student.name}><div><strong>{student.name}</strong><p>Next concept: {student.concept}</p><Progress value={student.mastery} label={`${student.name} mastery`} /></div><Pill>{student.mastery}%</Pill></div>)}</div>
      </Panel>
      <Panel title="Class-level weaknesses" subtitle="Topics flagged in fictional student records.">{weaknesses.map(([concept, count]) => <div className="row" key={concept}><strong>{concept}</strong><Pill tone="weak">{count} {count === 1 ? 'student' : 'students'}</Pill></div>)}</Panel>
      <Panel title="Assessment management" subtitle="Create and remove session-only assessment drafts.">
        <form className="form-stack" onSubmit={addAssessment}><label>Assessment title<input name="title" required maxLength={80} /></label><label>Due date<input name="date" type="date" required /></label><Button variant="primary" type="submit"><ClipboardList size={16} /> Create draft</Button></form>
        {!assessments.length && <Empty title="No assessment drafts" />}{assessments.map((item) => <div className="row" key={item.id}><div><strong>{item.title}</strong><p>Due {displayDay(item.date)}</p></div><Button size="small" onClick={() => setAssessments(assessments.filter((entry) => entry.id !== item.id))}>Remove</Button></div>)}
      </Panel>
      <Panel title="Lesson materials" subtitle="Draft fictional lesson notes for this visit.">
        <form className="form-stack" onSubmit={addMaterial}><label>Material title<input name="title" required maxLength={80} /></label><label>Notes<textarea name="notes" required maxLength={500} /></label><Button type="submit"><FileText size={16} /> Add material</Button></form>
        {!materials.length && <Empty title="No lesson materials" />}{materials.map((item) => <div className="row" key={item.id}><div><strong>{item.title}</strong><p>{item.notes}</p></div><Button size="small" onClick={() => setMaterials(materials.filter((entry) => entry.id !== item.id))}>Remove</Button></div>)}
      </Panel>
    </div>
  </>
}
