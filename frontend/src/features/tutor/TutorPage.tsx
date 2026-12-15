import { useMutation } from '@tanstack/react-query'
import { BookOpen, MessageSquare, Plus, Send, Sparkles, ThumbsDown, ThumbsUp } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useApp, useWorkspace } from '../../app/store'
import Mascot from '../../components/Mascot'
import { Button, ErrorState, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { newId } from '../../domain/learning'
import type { TutorMode, TutorRequest } from '../../domain/models'
import { mockTutor } from '../../services/mock'

const modes: TutorMode[] = ['Hint first', 'Simple explanation', 'Step by step', 'Practice question']

export default function TutorPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const update = useApp((state) => state.update)
  const [params] = useSearchParams()
  const documentFromLink = workspace.documents.find((doc) => doc.id === params.get('document'))
  const [documentId, setDocument] = useState(params.get('document') ?? '')
  const [subjectId, setSubject] = useState(params.get('subject') ?? documentFromLink?.subjectId ?? '')
  const [conceptId, setConcept] = useState(params.get('concept') ?? '')
  const [mode, setMode] = useState<TutorMode>('Hint first')
  const [conversationId, setConversation] = useState('')
  const [message, setMessage] = useState('')
  const active = workspace.conversations.find((conversation) => conversation.id === conversationId)
  const subject = workspace.subjects.find((item) => item.id === subjectId)
  const concept = workspace.concepts.find((item) => item.id === conceptId && item.subjectId === subjectId)
  const document = workspace.documents.find((item) => item.id === documentId && item.status === 'ready')
  const unavailable = !!documentId && !document
  const mutation = useMutation({
    mutationFn: ({ request }: { request: TutorRequest; conversationId: string }) => mockTutor.reply(request),
    onSuccess(reply, variables) {
      const turn = { id: newId(), question: variables.request.message, reply }
      update((current) => {
        const existing = current.conversations.find((conversation) => conversation.id === variables.conversationId)
        return { ...current, conversations: existing
          ? current.conversations.map((conversation) => conversation.id === existing.id ? { ...conversation, turns: [...conversation.turns, turn] } : conversation)
          : [{ id: variables.conversationId, title: variables.request.message.slice(0, 48), turns: [turn] }, ...current.conversations] }
      })
    },
  })
  function send(text: string) {
    if (!text.trim() || mutation.isPending || unavailable) return
    const id = conversationId || newId()
    setConversation(id)
    setMessage('')
    mutation.mutate({ request: { message: text.trim(), mode: text === 'Give me a practice question' ? 'Practice question' : mode, subject, concept, document }, conversationId: id })
  }
  function feedback(turnId: string, value: 'helpful' | 'unhelpful') {
    update((current) => ({ ...current, conversations: current.conversations.map((conversation) => conversation.id === conversationId
      ? { ...conversation, turns: conversation.turns.map((turn) => turn.id === turnId ? { ...turn, feedback: turn.feedback === value ? undefined : value } : turn) }
      : conversation) }))
  }
  function submit(event: FormEvent) { event.preventDefault(); send(message) }
  return <>
    <PageHeading title={t('AI Tutor')} description={t('Get a hint, break down a concept or try a targeted question.')} actions={<Pill tone="violet">{t('Deterministic demo · No AI inference')}</Pill>} />
    <div className="tutor-layout">
      <Panel title={t('Conversations')} action={<Button size="icon" aria-label={t('New conversation')} disabled={mutation.isPending} onClick={() => { setConversation(''); setMessage(''); mutation.reset() }}><Plus size={17} /></Button>}>
        {!workspace.conversations.length ? <p className="muted">{t('New chats appear here.')}</p> : <div className="stack compact">{workspace.conversations.map((conversation) => <Button key={conversation.id} className="history-link" disabled={mutation.isPending} variant={conversation.id === conversationId ? 'primary' : 'ghost'} onClick={() => { setConversation(conversation.id); mutation.reset() }}><MessageSquare size={15} /><span>{conversation.title}</span></Button>)}</div>}
      </Panel>
      <Panel className="tutor-panel">
        <div className="form-grid tutor-filters">
          <label>{t('Subject')}<select value={subjectId} onChange={(event) => { setSubject(event.target.value); setConcept(''); setDocument('') }}><option value="">{t('General study')}</option>{workspace.subjects.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
          <label>{t('Concept')}<select value={conceptId} onChange={(event) => setConcept(event.target.value)}><option value="">{t('No specific concept')}</option>{workspace.concepts.filter((item) => item.subjectId === subjectId).map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
          <label>{t('Document')}<select value={documentId} onChange={(event) => { const item = workspace.documents.find((doc) => doc.id === event.target.value); setDocument(event.target.value); if (item && item.subjectId !== subjectId) { setSubject(item.subjectId); setConcept('') } }}><option value="">{t('No document')}</option>{workspace.documents.filter((doc) => !subjectId || doc.subjectId === subjectId).map((doc) => <option key={doc.id} value={doc.id}>{doc.name}</option>)}</select></label>
           <label>{t('Teaching mode')}<select value={mode} onChange={(event) => setMode(event.target.value as TutorMode)}>{modes.map((item) => <option key={item} value={item}>{t(item)}</option>)}</select></label>
        </div>
        {unavailable && <ErrorState message={t('This document is unavailable for tutoring. Select a ready document or continue without one.')} retry={() => setDocument('')} />}
        <div className="conversation" aria-live="polite">
           {!active?.turns.length && !mutation.isPending && <div className="tutor-welcome"><span className="tutor-mascot"><Mascot state="greeting" paused={workspace.preferences.motion}/></span><h2>{concept ? t('Let’s work through {{concept}}', { concept: concept.name }) : t('What are you working on?')}</h2><p>{t('Replies use preset teaching patterns and local demo notes. Use fictional examples.')}</p><div className="actions"><Button size="small" onClick={() => send(concept ? `Help me with ${concept.name}` : 'How can I break down a difficult topic?')}>{t('Give me a starting hint')}</Button><Button size="small" onClick={() => send('Give me a practice question')}>{t('Give me a practice question')}</Button></div></div>}
          {active?.turns.map((turn) => <article className="chat-turn" key={turn.id}>
            <div className="user-message">{turn.question}</div><div className="tutor-message"><span className="icon-box tone-violet"><Sparkles size={16} /></span><div><strong>{t('NeuroLearn Tutor')}</strong><p>{turn.reply.text}</p>
              {turn.reply.citation && <div className="citation"><BookOpen size={15} /><span>{turn.reply.citation.label} · {turn.reply.citation.detail}</span></div>}
              <div className="actions"><Button size="icon" variant="ghost" aria-label={t('Helpful')} aria-pressed={turn.feedback === 'helpful'} onClick={() => feedback(turn.id, 'helpful')}><ThumbsUp size={15} /></Button><Button size="icon" variant="ghost" aria-label={t('Not helpful')} aria-pressed={turn.feedback === 'unhelpful'} onClick={() => feedback(turn.id, 'unhelpful')}><ThumbsDown size={15} /></Button></div>
            </div></div>
          </article>)}
          {mutation.isPending && <><p className="user-message">{mutation.variables?.request.message}</p><div className="processing-state"><Mascot state="thinking" paused={workspace.preferences.motion}/><Skeleton label={t('Preparing a demo response')}/></div></>}
          {mutation.isError && <ErrorState message={t('The demo reply couldn’t be prepared.')} retry={() => { if (mutation.variables) mutation.mutate(mutation.variables) }} />}
        </div>
        {active?.turns.at(-1)?.reply.followups && <div className="actions followups">{active.turns.at(-1)!.reply.followups.map((item) => <Button size="small" key={item} disabled={mutation.isPending || unavailable} onClick={() => send(item)}>{item}</Button>)}</div>}
        <form className="composer" onSubmit={submit}><label className="sr-only" htmlFor="tutor-message">{t('Ask the demo tutor')}</label><input id="tutor-message" placeholder={t('Ask about a concept…')} value={message} maxLength={300} onChange={(event) => setMessage(event.target.value)} /><Button type="submit" variant="primary" disabled={!message.trim() || unavailable || mutation.isPending} aria-label={t('Send question')}><Send size={17} /></Button></form>
         {concept && <Link className="text-link" to={`/app/exams?subject=${subjectId}&concept=${concept.id}&mode=practice`}>{t('Start focused practice on {{concept}}', { concept: concept.name })}</Link>}
      </Panel>
    </div>
  </>
}
