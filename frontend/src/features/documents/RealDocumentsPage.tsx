import { useQuery } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Empty, ErrorState, Modal, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { http } from '../../services/http'

export default function RealDocumentsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const [params, setParams] = useSearchParams()
  const [upload, setUpload] = useState(false)
  const [confirm, setConfirm] = useState(false)
  const [busy, setBusy] = useState(false)
  const [offset, setOffset] = useState(0)
  const library = useQuery({ queryKey: ['document-library'], queryFn: http.documents,
    refetchInterval: (query) => query.state.data?.items.some((item) => ['uploaded', 'pending', 'processing'].includes(item.status)) ? 2200 : false })
  const docs = library.data?.items ?? []
  const selected = docs.find((doc) => doc.id === params.get('document')) ?? docs[0]
  const sections = useQuery({ queryKey: ['document-sections', selected?.id, offset], enabled: selected?.status === 'completed',
    queryFn: () => http.sections(selected!.id, offset) })

  async function run(action: () => Promise<void>) {
    if (busy) return
    setBusy(true)
    try { await action(); await library.refetch(); await useApp.getState().refresh() }
    catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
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
    <PageHeading eyebrow="LEARN FROM YOUR MATERIAL" title={t('Smart Documents')} description="Upload a private text PDF or UTF-8 document and read extracted sections."
      actions={<Button variant="primary" disabled={!workspace.subjects.length} onClick={() => setUpload(true)}>Upload document</Button>} />
    <div className="split-layout document-layout">
      <Panel title="Document library">
        {library.isPending ? <Skeleton label="Loading documents" /> : library.isError ? <ErrorState message="Could not load your documents." retry={() => void library.refetch()} />
          : docs.length ? <div className="rows">{docs.map((doc) => <button className="row library-button" key={doc.id} type="button" aria-pressed={selected?.id === doc.id}
            onClick={() => { setParams({ document: doc.id }); setOffset(0) }}><strong>{doc.name}</strong><Pill>{doc.status}</Pill></button>)}</div>
            : <Empty title="No documents yet" description={workspace.subjects.length ? 'Upload a supported file to extract its text.' : 'Create a subject before uploading.'} />}
      </Panel>
      {selected && <Panel title={selected.name} subtitle="Private document" action={<Pill>{selected.status}</Pill>}>
        <div className="actions"><Button onClick={() => void download()}>Download original</Button><Button variant="danger" onClick={() => setConfirm(true)}>Delete document</Button></div>
        {selected.status === 'failed' ? <ErrorState message={selected.errorCode === 'no_extractable_text' ? 'No text layer was found. Scanned PDFs require OCR, which is not connected.' : 'This document could not be extracted.'}
          retry={() => void run(async () => { await http.retryDocument(selected.id) })} /> : selected.status !== 'completed' ? <Skeleton label="Extracting document text" />
          : sections.isError ? <ErrorState message="Extracted text could not be loaded." retry={() => void sections.refetch()} /> : sections.isPending ? <Skeleton label="Loading extracted text" />
            : <div className="stack">
              <h3>Extracted text</h3>
              {sections.data?.items.map((section) => <pre className="document-preview" key={section.number}>{section.text}</pre>)}
              <div className="actions"><Button disabled={!offset} onClick={() => setOffset(Math.max(0, offset - 6))}>Previous sections</Button>
                <Button disabled={offset + 6 >= (sections.data?.total ?? 0)} onClick={() => setOffset(offset + 6)}>Next sections</Button></div>
            </div>}
      </Panel>}
    </div>
    <Modal open={upload} onOpenChange={setUpload} title="Upload document" description="PDF or UTF-8 TXT, up to 5 MB. Your original file and extracted text are private.">
      <form className="form-stack" onSubmit={send}>
        <label>File<input name="file" type="file" accept=".pdf,.txt" required /></label>
        <label>Subject<select name="subjectId" defaultValue={params.get('subject') ?? workspace.subjects[0]?.id} required>
          {workspace.subjects.map((subject) => <option key={subject.id} value={subject.id}>{subject.name}</option>)}
        </select></label>
        <Button type="submit" variant="primary" disabled={busy}>Upload and extract</Button>
      </form>
    </Modal>
    <Modal open={confirm} onOpenChange={setConfirm} title="Delete document?" description="The original file and extracted sections will be removed.">
      <Button variant="danger" disabled={busy} onClick={() => void run(async () => {
        if (selected) await http.deleteDocument(selected.id)
        setConfirm(false); setParams({}); setOffset(0)
      })}>Delete permanently</Button>
    </Modal>
  </>
}
