import { useQuery, useQueryClient } from '@tanstack/react-query'
import { BookOpen, MessageSquare, Pencil, Plus, Send, Sparkles, Square, Trash2 } from 'lucide-react'
import { lazy, Suspense, useRef, useState, type FormEvent } from 'react'
import Markdown from 'react-markdown'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useWorkspace } from '../../app/store'
import Mascot from '../../components/Mascot'
import { Button, ErrorState, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { HttpProblem, http, streamTutorTurn, type TutorCitationDto } from '../../services/http'

type LiveTurn = {
  userText: string; streamingText: string; status: 'streaming' | 'stopped' | 'error'; errorMessage?: string
  citations?: TutorCitationDto[]
}

const MathMessage = lazy(() => import('./MathMessage'))
const mathMarkup = /\$\$[\s\S]+?\$\$|\$[^$\n]+\$|```math\b/

function TutorMarkdown({ children }: { children: string }) {
  const plain = <Markdown skipHtml disallowedElements={['img']}>{children}</Markdown>
  return <div className="markdown">{mathMarkup.test(children)
    ? <Suspense fallback={plain}><MathMessage text={children}/></Suspense> : plain}</div>
}

export default function RealTutorPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const queryClient = useQueryClient()
  const [params, setParams] = useSearchParams()
  const documentFromLink = workspace.documents.find((doc) => doc.id === params.get('document'))
  const [documentId, setDocument] = useState(params.get('document') ?? '')
  const [subjectId, setSubject] = useState(params.get('subject') ?? documentFromLink?.subjectId ?? '')
  const [conceptId, setConcept] = useState(params.get('concept') ?? '')
  const [message, setMessage] = useState('')
  const [messageOffset, setMessageOffset] = useState(0)
  const [live, setLive] = useState<LiveTurn>()
  const [busy, setBusy] = useState(false)
  const [renaming, setRenaming] = useState<string>()
  const controllerRef = useRef<AbortController>()
  const conversationId = params.get('conversation') ?? ''
  const concept = workspace.concepts.find((item) => item.id === conceptId && item.subjectId === subjectId)
  const document = workspace.documents.find((item) => item.id === documentId && item.status === 'ready')
  const unavailable = !!documentId && !document

  const conversations = useQuery({ queryKey: ['tutor-conversations'], queryFn: http.tutorConversations })
  const messages = useQuery({
    queryKey: ['tutor-messages', conversationId, messageOffset],
    queryFn: () => http.tutorMessages(conversationId, messageOffset),
    enabled: !!conversationId,
  })

  function selectConversation(id: string) {
    setParams((current) => {
      const next = new URLSearchParams(current)
      if (id) next.set('conversation', id); else next.delete('conversation')
      return next
    })
    setMessageOffset(0)
    setLive(undefined)
  }

  async function run(action: () => Promise<void>) {
    if (busy) return
    setBusy(true)
    try { await action() } catch (error) { notifyApiError(error) } finally { setBusy(false) }
  }

  async function renameConversation(id: string, title: string) {
    if (!title.trim()) return
    await run(async () => {
      await http.renameTutorConversation(id, title.trim())
      await queryClient.invalidateQueries({ queryKey: ['tutor-conversations'] })
      setRenaming(undefined)
    })
  }

  async function deleteConversation(id: string) {
    await run(async () => {
      await http.deleteTutorConversation(id)
      if (id === conversationId) selectConversation('')
      await queryClient.invalidateQueries({ queryKey: ['tutor-conversations'] })
    })
  }

  async function send(text: string) {
    if (!text.trim() || busy || unavailable) return
    setBusy(true)
    setMessage('')
    let convId = conversationId
    const isNewConversation = !convId
    try {
      if (isNewConversation) {
        const created = await http.createTutorConversation(text.trim().slice(0, 48))
        convId = created.id
        selectConversation(created.id)
        await queryClient.invalidateQueries({ queryKey: ['tutor-conversations'] })
      }
      setLive({ userText: text.trim(), streamingText: '', status: 'streaming' })
      const controller = new AbortController()
      controllerRef.current = controller
      for await (const frame of streamTutorTurn(
        { message: text.trim(), conversationId: convId, conceptId: conceptId || undefined, documentId: document ? documentId : undefined },
        controller.signal,
      )) {
        // The one trailing frame carrying citations has empty deltaText - append text for ordinary frames,
        // attach citations when they arrive instead (resolved by a parallel call on the backend, so this frame
        // can land noticeably after the visible text already finished).
        setLive((current) => current
          ? frame.citations?.length ? { ...current, citations: frame.citations } : { ...current, streamingText: current.streamingText + frame.deltaText }
          : current)
      }
      setLive(undefined)
      // For a brand-new conversation, `messages` here is still bound to the stale (empty) conversationId from
      // this render - react-query will fetch the real queryKey on its own once selectConversation's setParams
      // takes effect and the component re-renders, so an explicit refetch would only hit a stale/empty key.
      if (!isNewConversation) await messages.refetch()
      await queryClient.invalidateQueries({ queryKey: ['tutor-conversations'] })
    } catch (error) {
      if (error instanceof DOMException && error.name === 'AbortError') {
        setLive((current) => current ? { ...current, status: 'stopped' } : current)
      } else {
        const text2 = error instanceof HttpProblem ? error.message : 'The AI tutor could not respond right now.'
        setLive((current) => current ? { ...current, status: 'error', errorMessage: text2 } : current)
      }
    } finally {
      setBusy(false)
      controllerRef.current = undefined
    }
  }

  function stop() { controllerRef.current?.abort() }
  function submit(event: FormEvent) { event.preventDefault(); void send(message) }
  function retry() { if (live) void send(live.userText) }

  const items = messages.data?.items ?? []
  const hasEarlier = (messages.data?.total ?? 0) > items.length && messageOffset === 0

  return <>
    <PageHeading title={t('AI Tutor')} description={t('Get a hint, break down a concept or try a targeted question.')} actions={<Pill tone="violet">{t('Student workspace')}</Pill>} />
    <div className="tutor-layout">
      <Panel title={t('Conversations')} action={<Button size="icon" aria-label={t('New conversation')} disabled={busy} onClick={() => selectConversation('')}><Plus size={17} /></Button>}>
        {conversations.isPending ? <Skeleton label={t('Loading conversations')} /> : conversations.isError
          ? <ErrorState message={t('Could not load your conversations.')} retry={() => void conversations.refetch()} />
          : !conversations.data?.length ? <p className="muted">{t('New chats appear here.')}</p>
          : <div className="stack compact">{conversations.data.map((item) => renaming === item.id
              ? <form key={item.id} className="composer" onSubmit={(event) => { event.preventDefault(); void renameConversation(item.id, new FormData(event.currentTarget).get('title') as string) }}>
                  <input name="title" defaultValue={item.title} maxLength={90} autoFocus />
                  <Button type="submit" size="icon" aria-label={t('Save title')}><Pencil size={14} /></Button>
                </form>
              : <div key={item.id} className="row" style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
                  <Button className="history-link" disabled={busy} variant={item.id === conversationId ? 'primary' : 'ghost'} onClick={() => selectConversation(item.id)}><MessageSquare size={15} /><span>{item.title}</span></Button>
                  <Button size="icon" variant="ghost" aria-label={t('Rename')} onClick={() => setRenaming(item.id)}><Pencil size={14} /></Button>
                  <Button size="icon" variant="ghost" aria-label={t('Delete')} disabled={busy} onClick={() => void deleteConversation(item.id)}><Trash2 size={14} /></Button>
                </div>)}</div>}
      </Panel>
      <Panel className="tutor-panel">
        <div className="form-grid tutor-filters">
          <label>{t('Subject')}<select value={subjectId} onChange={(event) => { setSubject(event.target.value); setConcept(''); setDocument('') }}><option value="">{t('General study')}</option>{workspace.subjects.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
          <label>{t('Concept')}<select value={conceptId} onChange={(event) => setConcept(event.target.value)}><option value="">{t('No specific concept')}</option>{workspace.concepts.filter((item) => item.subjectId === subjectId).map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
          <label>{t('Document')}<select value={documentId} onChange={(event) => { const item = workspace.documents.find((doc) => doc.id === event.target.value); setDocument(event.target.value); if (item && item.subjectId !== subjectId) { setSubject(item.subjectId); setConcept('') } }}><option value="">{t('No document')}</option>{workspace.documents.filter((doc) => !subjectId || doc.subjectId === subjectId).map((doc) => <option key={doc.id} value={doc.id}>{doc.name} ({doc.status})</option>)}</select></label>
        </div>
        {unavailable && <ErrorState message={t('This document is not ready for tutoring yet. Select a ready document or continue without one.')} retry={() => setDocument('')} />}
        <div className="conversation" aria-live="polite">
          {hasEarlier && <Button size="small" variant="ghost" disabled={messages.isFetching} onClick={() => setMessageOffset((offset) => offset + 50)}>{t('Load earlier messages')}</Button>}
          {!conversationId && !live
            ? <div className="tutor-welcome"><span className="tutor-mascot"><Mascot state="greeting" paused={workspace.preferences.motion}/></span><h2>{concept ? `Let’s work through ${concept.name}` : t('What are you working on?')}</h2><p>{t('Ask a question to get a hint or work through a concept with your configured AI provider.')}</p><div className="actions"><Button size="small" onClick={() => void send(concept ? `Help me with ${concept.name}` : 'How can I break down a difficult topic?')}>{t('Give me a starting hint')}</Button></div></div>
            : messages.isPending ? <Skeleton label={t('Loading conversation')} />
            : messages.isError ? <ErrorState message={t('Could not load this conversation.')} retry={() => void messages.refetch()} />
            : <>{items.map((item) => item.role === 'user'
                ? <p className="user-message" key={item.id}>{item.text}</p>
                : <article className="chat-turn" key={item.id}><div className="tutor-message"><span className="icon-box tone-violet"><Sparkles size={16} /></span><div><strong>{t('NeuroLearn Tutor')}</strong><TutorMarkdown>{item.text}</TutorMarkdown>
                  </div></div></article>)}</>}
          {live && <article className="chat-turn">
            <p className="user-message">{live.userText}</p>
            <div className="tutor-message"><span className="tutor-mascot"><Mascot state={live.status === 'error' ? 'error' : live.status === 'stopped' ? 'idle' : 'thinking'} paused={workspace.preferences.motion}/></span><div><strong>{t('NeuroLearn Tutor')}</strong>
              {live.status === 'error'
                ? <ErrorState message={live.errorMessage ?? 'The AI tutor is temporarily unavailable.'} retry={retry} />
                : <><TutorMarkdown>{live.streamingText}</TutorMarkdown>{live.status === 'streaming' && <span className="muted">{live.streamingText ? '…' : t('Thinking…')}</span>}{live.status === 'stopped' && <p className="muted">{t('Generation stopped.')}</p>}</>}
              {live.citations?.map((citation) => {
                const sourceDoc = workspace.documents.find((doc) => doc.id === citation.documentId)
                return <Link key={citation.chunkId} className="citation" to={`/app/documents?document=${citation.documentId}`}>
                  <BookOpen size={15} /><span>{sourceDoc?.name ?? 'Source document'} · {citation.quote}</span>
                </Link>
              })}
            </div></div>
          </article>}
        </div>
        <form className="composer" onSubmit={submit}>
          <label className="sr-only" htmlFor="tutor-message">{t('Ask the tutor')}</label>
          <textarea id="tutor-message" rows={1} placeholder={t('Ask about a concept…')} value={message} maxLength={1000} disabled={busy} onChange={(event) => setMessage(event.target.value)}
            onKeyDown={(event) => {
              if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
                event.preventDefault()
                event.currentTarget.form?.requestSubmit()
              }
            }}/>
          {busy && live?.status === 'streaming'
            ? <Button type="button" variant="danger" aria-label={t('Stop generating')} onClick={stop}><Square size={16} /></Button>
            : <Button type="submit" variant="primary" disabled={!message.trim() || unavailable || busy} aria-label={t('Send question')}><Send size={17} /></Button>}
        </form>
      </Panel>
    </div>
  </>
}
