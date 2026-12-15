import { useMutation } from '@tanstack/react-query'
import { BookOpen, FileText, Layers, MessageSquare, Upload } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useApp, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, Modal, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { DocumentDrop } from '../../components/DocumentDrop'
import { day, newId } from '../../domain/learning'
import type { DocumentRecord } from '../../domain/models'
import { mockDocuments } from '../../services/mock'

function validateFile(file: File) {
  if (!/\.(pdf|txt)$/i.test(file.name)) return 'Choose a PDF or plain text (.txt) file.'
  if (file.size === 0 || file.size > 5 * 1024 * 1024) return 'Choose a nonempty file no larger than 5 MB.'
  return ''
}

export default function DocumentsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const [upload, setUpload] = useState(false)
  const [error, setError] = useState('')
  const [preview, setPreview] = useState<{ id: string; url?: string; text?: string }>()
  const previewUrl = useRef<string>()
  useEffect(() => () => { if (previewUrl.current) URL.revokeObjectURL(previewUrl.current) }, [])
  const selected = workspace.documents.find((doc) => doc.id === params.get('document')) ?? workspace.documents[0]
  const concepts = workspace.concepts.filter((concept) => selected?.conceptIds.includes(concept.id))
  const processing = useMutation({
    mutationFn: (record: DocumentRecord) => mockDocuments.process(record, workspace.concepts),
    onSuccess: (result, record) => update((current) => ({ ...current, documents: current.documents.map((doc) => doc.id === record.id ? { ...doc, ...result, status: 'ready' } : doc) })),
    onError: (_, record) => update((current) => ({ ...current, documents: current.documents.map((doc) => doc.id === record.id ? { ...doc, status: 'failed' } : doc) })),
  })
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const file = form.get('file')
    if (!(file instanceof File)) return
    const validation = validateFile(file)
    if (validation) { setError(validation); return }
    const kind = /\.pdf$/i.test(file.name) ? 'PDF' : 'TXT'
    const id = newId()
    try {
      if (kind === 'PDF' && !((await file.slice(0, 1024).text()).includes('%PDF-'))) { setError('The file does not have a recognizable PDF header.'); return }
      if (previewUrl.current) URL.revokeObjectURL(previewUrl.current)
      previewUrl.current = kind === 'PDF' ? URL.createObjectURL(new Blob([file], { type: 'application/pdf' })) : undefined
      setPreview({ id, url: previewUrl.current, text: kind === 'TXT' ? await file.slice(0, 16000).text() : undefined })
      const record: DocumentRecord = { id, subjectId: String(form.get('subject')), name: file.name.slice(0, 100), kind, status: 'processing', summary: '', conceptIds: [], text: '', size: file.size }
      update((current) => ({ ...current, documents: [record, ...current.documents] }))
      setParams({ document: id }); setUpload(false)
      processing.mutate(record)
    } catch { setError('This file couldn’t be opened. Choose a different file.') }
  }
  function createDeck() {
    if (!selected || !concepts.length) return
    const id = newId()
    update((current) => ({ ...current, decks: [...current.decks, {
      id, name: selected.name.replace(/\.[^.]+$/, ''), cards: concepts.map((concept) => ({ id: newId(), front: `Explain ${concept.name}.`, back: concept.summary, due: day(), interval: 0 })),
    }] }))
    notify(t('Demo flashcard deck created.'))
    navigate(`/app/flashcards?deck=${id}`)
  }
  return <>
    <PageHeading title={t('Smart Documents')} description={t('Keep study notes in one place and explore demo summaries, concepts and practice.')} actions={<Button variant="primary" disabled={!workspace.subjects.length} onClick={() => { setError(''); setUpload(true) }}><Upload size={17} /> {t('Add document')}</Button>} />
    <div className="split-layout document-layout">
      <Panel title={t('Document library')} subtitle={t('Local workspace materials')}>
        {workspace.documents.length ? <div className="rows">{workspace.documents.map((doc) => <button className="row library-button" type="button" aria-pressed={selected?.id === doc.id} key={doc.id} onClick={() => setParams({ document: doc.id })}><span className="row-label"><span className="icon-box tone-violet"><FileText size={17} /></span><span><strong>{doc.name}</strong><small>{workspace.subjects.find((subject) => subject.id === doc.subjectId)?.name}</small></span></span><Pill>{t(doc.status)}</Pill></button>)}</div> : <Empty title={t('No documents yet')} description={t(workspace.subjects.length ? 'Add a fictional PDF or text file to try the demo.' : 'Create a subject before uploading.')} action={!workspace.subjects.length && <Button asChild><Link to="/app/subjects">{t('Manage subjects')}</Link></Button>} />}
      </Panel>
      {selected && <div className="stack">
        <Panel title={selected.name} subtitle={t('Document preview')} action={<Pill>{selected.kind}</Pill>}>
          {selected.text || (preview?.id === selected.id && preview.text !== undefined) ? <pre className="document-preview">{selected.text || preview?.text}</pre> : preview?.id === selected.id && preview.url ? <Button asChild><a href={preview.url} target="_blank" rel="noreferrer">{t('Open PDF preview')}</a></Button> : <Empty title={t('Original file preview unavailable')} description={t('Uploaded file contents aren’t stored. Re-add the file to preview it again.')} />}
        </Panel>
        <Panel title={t('Demo summary and concepts')} subtitle={t('Generated from subject fixtures. File contents are not analyzed.')}>
          {selected.status === 'processing' && processing.isPending ? <Skeleton label={t('Simulating document processing')} /> : selected.status !== 'ready' ?
            <ErrorState message={t('Processing was interrupted or failed.')} retry={() => { update((current) => ({ ...current, documents: current.documents.map((doc) => doc.id === selected.id ? { ...doc, status: 'processing' } : doc) })); processing.mutate(selected) }} /> : <>
            <p className="muted">{selected.summary}</p>
            <div className="actions">{concepts.map((concept) => <Button size="small" key={concept.id} asChild><Link to={`/app/map?subject=${concept.subjectId}&concept=${concept.id}`}>{concept.name}</Link></Button>)}</div>
            <div className="actions document-actions">
              <Button variant="primary" asChild><Link to={`/app/tutor?document=${selected.id}`}><MessageSquare size={16} /> {t('Ask document')}</Link></Button>
              {concepts.length ? <Button asChild><Link to={`/app/exams?subject=${selected.subjectId}&mode=practice&document=${selected.id}`}><BookOpen size={16} /> {t('Generate demo quiz')}</Link></Button> : <Button disabled><BookOpen size={16} /> {t('Generate demo quiz')}</Button>}
              <Button disabled={!concepts.length} onClick={createDeck}><Layers size={16} /> {t('Generate flashcards')}</Button>
            </div>
          </>}
        </Panel>
      </div>}
    </div>
    <Modal open={upload} onOpenChange={setUpload} title={t('Add a demo document')} description={t('PDF or TXT, up to 5 MB. Use fictional files only. No file bytes are sent to a server or persisted.')}>
      <form className="form-stack" onSubmit={(event) => void submit(event)}>
        <DocumentDrop paused={workspace.preferences.motion}/>
        <label>{t('Subject')}<select name="subject" required defaultValue={params.get('subject') ?? selected?.subjectId ?? workspace.subjects[0]?.id}>{workspace.subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}</select></label>
         {error && <ErrorState message={t(error)} />}
        <Button variant="primary" type="submit"><Upload size={16} /> {t('Run demo processing')}</Button>
      </form>
    </Modal>
  </>
}
