import { useQuery } from '@tanstack/react-query'
import { useEffect, useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, Modal, PageHeading, Panel, Pill, Progress, Skeleton } from '../../components/ui'
import { DocumentDrop } from '../../components/DocumentDrop'
import Mascot from '../../components/Mascot'
import { http, type ConceptConfirmItem, type ConceptConfirmResult } from '../../services/http'

type ConceptDraft = { selected: boolean; name: string; summary: string; topicName: string }

export default function RealDocumentsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const [params, setParams] = useSearchParams()
  const [upload, setUpload] = useState(false)
  const [confirm, setConfirm] = useState(false)
  const [busy, setBusy] = useState(false)
  const [offset, setOffset] = useState(0)
  const [drafts, setDrafts] = useState<ConceptDraft[]>()
  const [draftsForDocument, setDraftsForDocument] = useState<string>()
  const [selectedPrereqs, setSelectedPrereqs] = useState<string[]>([])
  const [confirmResults, setConfirmResults] = useState<ConceptConfirmResult[]>()
  const library = useQuery({ queryKey: ['document-library'], queryFn: http.documents,
    refetchInterval: (query) => query.state.data?.items.some((item) => ['uploaded', 'pending', 'processing'].includes(item.status)) ? 2200 : false })
  const docs = library.data?.items ?? []
  const selected = docs.find((doc) => doc.id === params.get('document')) ?? docs[0]
  const sections = useQuery({ queryKey: ['document-sections', selected?.id, offset], enabled: selected?.status === 'completed',
    queryFn: () => http.sections(selected!.id, offset) })
  const intelligence = useQuery({ queryKey: ['document-intelligence', selected?.id], enabled: selected?.status === 'completed',
    queryFn: () => http.documentIntelligence(selected!.id),
    refetchInterval: (query) => ['NotStarted', 'Pending', 'Processing'].includes(query.state.data?.status ?? '') ? 2200 : false })

  // Initialize editable drafts once per document, the first time its suggestions arrive - a background-worker
  // refetch (polling) must never clobber edits the student already started making to these fields.
  useEffect(() => {
    if (selected?.id && selected.id !== draftsForDocument) { setDrafts(undefined); setDraftsForDocument(selected.id); setSelectedPrereqs([]); setConfirmResults(undefined) }
  }, [selected?.id, draftsForDocument])
  useEffect(() => {
    if (intelligence.data?.status === 'Completed' && !drafts && selected?.id === draftsForDocument)
      setDrafts(intelligence.data.concepts.map((c) => ({ selected: true, name: c.name, summary: c.summary, topicName: 'Document concepts' })))
  }, [intelligence.data, drafts, selected?.id, draftsForDocument])

  async function run(action: () => Promise<void>) {
    if (busy) return
    setBusy(true)
    try { await action(); await library.refetch(); await useApp.getState().refresh() }
    catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
  }
  function updateDraft(index: number, patch: Partial<ConceptDraft>) {
    setDrafts((current) => current?.map((item, i) => i === index ? { ...item, ...patch } : item))
  }
  function togglePrereq(name: string) {
    setSelectedPrereqs((current) => current.includes(name) ? current.filter((item) => item !== name) : [...current, name])
  }
  async function confirmConcepts() {
    if (!selected || !drafts) return
    const items: ConceptConfirmItem[] = drafts.filter((d) => d.selected && d.name.trim() && d.summary.trim())
      .map((d) => ({ name: d.name.trim(), summary: d.summary.trim(), topicName: d.topicName.trim() || 'Document concepts', prerequisiteNames: selectedPrereqs }))
    if (!items.length) return
    await run(async () => { setConfirmResults(await http.confirmDocumentConcepts(selected.id, items)); await intelligence.refetch() })
  }
  function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    void run(async () => {
      const doc = await http.upload(form)
      setParams({ document: doc.id }); setUpload(false); setOffset(0)
    })
  }
  async function download() {
    if (!selected) return
    try {
      const url = URL.createObjectURL(await http.documentContent(selected.id))
      const link = document.createElement('a')
      link.href = url; link.download = selected.name; link.click()
      window.setTimeout(() => URL.revokeObjectURL(url), 15_000)
    } catch (error) { notifyApiError(error) }
  }
  return <>
    <PageHeading title={t('Smart Documents')} description={t('Upload a private PDF or UTF-8 text document. Read extracted sections and review suggested concepts.')}
      actions={<Button variant="primary" disabled={!workspace.subjects.length} onClick={() => setUpload(true)}>{t('Upload document')}</Button>} />
    <div className="split-layout document-layout">
      <Panel title={t('Document library')}>
        {library.isPending ? <Skeleton label={t('Loading documents')} /> : library.isError ? <ErrorState message={t('Could not load your documents.')} retry={() => void library.refetch()} />
          : docs.length ? <div className="rows">{docs.map((doc) => <button className="row library-button" key={doc.id} type="button" aria-pressed={selected?.id === doc.id}
             onClick={() => { setParams({ document: doc.id }); setOffset(0) }}><strong>{doc.name}</strong><Pill>{t(doc.status)}</Pill></button>)}</div>
            : <Empty title={t('No documents yet')} description={workspace.subjects.length ? t('Upload a supported file to extract its text.') : t('Create a subject before uploading.')} />}
      </Panel>
       {selected && <Panel title={selected.name} subtitle={t('Private document')} action={<Pill>{t(selected.status)}</Pill>}>
        <div className="actions"><Button onClick={() => void download()}>{t('Download original')}</Button><Button variant="danger" onClick={() => setConfirm(true)}>{t('Delete document')}</Button></div>
        {selected.status === 'failed' ? <ErrorState message={selected.errorCode === 'no_extractable_text' ? t('No extractable text was found in this document.') : t('This document could not be extracted.')}
          retry={() => void run(async () => { await http.retryDocument(selected.id) })} /> : selected.status !== 'completed' ? <div className="processing-state"><Mascot state="reading" paused={workspace.preferences.motion}/><Skeleton label={t('Extracting document text')}/></div>
          : sections.isError ? <ErrorState message={t('Extracted text could not be loaded.')} retry={() => void sections.refetch()} /> : sections.isPending ? <Skeleton label={t('Loading extracted text')} />
            : <div className="stack">
              <h3>{t('Extracted text')}</h3>
              {sections.data?.items.map((section) => <pre className="document-preview" key={section.number}>{section.text}</pre>)}
              <div className="actions"><Button disabled={!offset} onClick={() => setOffset(Math.max(0, offset - 6))}>{t('Previous sections')}</Button>
                <Button disabled={offset + 6 >= (sections.data?.total ?? 0)} onClick={() => setOffset(offset + 6)}>{t('Next sections')}</Button></div>
            </div>}
        {selected.status === 'completed' && <div className="stack">
          <h3>{t('AI analysis')}</h3>
          {intelligence.isPending ? <Skeleton label={t('Loading analysis')} />
            : intelligence.isError ? <ErrorState message={t('Could not load the AI analysis.')} retry={() => void intelligence.refetch()} />
            : intelligence.data?.status === 'Unavailable' ? <p className="muted">{t("AI analysis is not configured for this workspace yet — summaries and concept suggestions aren't available until an AI provider key is set.")}</p>
            : intelligence.data?.status === 'Failed' ? <ErrorState message={t('The AI analysis could not be completed.')} retry={() => void run(async () => { await http.retryDocumentIntelligence(selected.id); await intelligence.refetch() })} />
            : intelligence.data?.status !== 'Completed' ? <Skeleton label={t('Analyzing document')} />
            : <div className="stack compact">
                <p>{intelligence.data.summary}</p>
                <div className="actions">{intelligence.data.keywords.map((word) => <Pill key={word}>{word}</Pill>)}</div>
                {intelligence.data.chunksTotal > 0 && <Progress value={Math.round(intelligence.data.chunksEmbedded / intelligence.data.chunksTotal * 100)}
                   label={t('Embedding progress: {{done}} of {{total}} chunks', { done: intelligence.data.chunksEmbedded, total: intelligence.data.chunksTotal })} />}
                {drafts?.length ? <>
                  <h4>{t('Suggested concepts')}</h4>
                  <p className="muted">{t('Review and edit before adding these to your curriculum. Nothing here is saved yet.')}</p>
                  {drafts.map((draft, index) => <div className="row" key={index}>
                    <label style={{ display: 'flex', alignItems: 'flex-start', gap: 8 }}>
                      <input type="checkbox" checked={draft.selected} onChange={(event) => updateDraft(index, { selected: event.target.checked })} />
                      <span className="stack compact" style={{ flex: 1 }}>
                        <input value={draft.name} maxLength={55} onChange={(event) => updateDraft(index, { name: event.target.value })} aria-label={t('Concept name')} />
                        <textarea value={draft.summary} maxLength={1200} onChange={(event) => updateDraft(index, { summary: event.target.value })} aria-label={t('Concept summary')} />
                        <input value={draft.topicName} maxLength={55} onChange={(event) => updateDraft(index, { topicName: event.target.value })} aria-label={t('Topic name')} />
                      </span>
                    </label>
                  </div>)}
                  {intelligence.data.prerequisiteSuggestions.length > 0 && <div className="stack compact">
                    <p className="muted">{t('Suggested prerequisites (attached to every confirmed concept above):')}</p>
                    <div className="actions">{intelligence.data.prerequisiteSuggestions.map((name) => <Button key={name} size="small"
                      variant={selectedPrereqs.includes(name) ? 'primary' : 'secondary'} onClick={() => togglePrereq(name)}>{name}</Button>)}</div>
                  </div>}
                  <Button variant="primary" disabled={busy || !drafts.some((d) => d.selected)} onClick={() => void confirmConcepts()}>{t('Confirm selected concepts')}</Button>
                  {confirmResults && <ul className="stack compact">{confirmResults.map((result) => <li key={result.name}>
                     <Pill tone={result.conceptId ? 'violet' : undefined}>{result.name}: {t(result.status)}</Pill></li>)}</ul>}
                </> : <p className="muted">{t('No concept suggestions were found for this document.')}</p>}
              </div>}
        </div>}
      </Panel>}
    </div>
    <Modal open={upload} onOpenChange={setUpload} title={t('Upload document')} description={t('PDF or UTF-8 TXT, up to 5 MB. Your original file and extracted text are private.')}>
      <form className="form-stack" onSubmit={send}>
        <DocumentDrop paused={workspace.preferences.motion}/>
        <label>{t('Subject')}<select name="subjectId" defaultValue={params.get('subject') ?? workspace.subjects[0]?.id} required>
          {workspace.subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}
        </select></label>
        <Button type="submit" variant="primary" disabled={busy}>{t('Upload and extract')}</Button>
      </form>
    </Modal>
    <Modal open={confirm} onOpenChange={setConfirm} title={t('Delete document?')} description={t('The original file and extracted sections will be removed.')}>
      <Button variant="danger" disabled={busy} onClick={() => void run(async () => {
        if (selected) await http.deleteDocument(selected.id)
        setConfirm(false); setParams({}); setOffset(0)
      })}>{t('Delete permanently')}</Button>
    </Modal>
  </>
}
