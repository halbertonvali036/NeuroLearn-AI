import { Layers, Pencil, Plus, RotateCcw, Sparkles } from 'lucide-react'
import { useRef, useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import Mascot from '../../components/Mascot'
import { Button, Empty, Modal, PageHeading, Panel, Pill, Progress } from '../../components/ui'
import { day, displayDay, newId, rateCard } from '../../domain/learning'
import type { Flashcard, Rating } from '../../domain/models'
import { backendMode, http, type GeneratedCard } from '../../services/http'

const ratings: Rating[] = ['Again', 'Hard', 'Good', 'Easy']
type Draft = GeneratedCard & { selected: boolean }

export default function FlashcardsPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const [params, setParams] = useSearchParams()
  const deck = workspace.decks.find((item) => item.id === params.get('deck')) ?? workspace.decks[0]
  const [editor, setEditor] = useState<'deck' | 'card'>()
  const [editing, setEditing] = useState<Flashcard>()
  const [queue, setQueue] = useState<string[]>()
  const [index, setIndex] = useState(0)
  const [flipped, setFlipped] = useState(false)
  const [busy, setBusy] = useState(false)
  const [generateOpen, setGenerateOpen] = useState(false)
  const [generateCount, setGenerateCount] = useState(5)
  const [generateConceptId, setGenerateConceptId] = useState('')
  const [drafts, setDrafts] = useState<Draft[]>()
  const submission = useRef<{ id: string; card: string; rating: Rating }>()
  const isDue = (card: Flashcard) => card.nextReview ? Date.parse(card.nextReview) <= Date.now() : card.due <= day()
  const due = deck?.cards.filter(isDue) ?? []
  const reviewing = queue && deck?.cards.find((card) => card.id === queue[index])

  async function run(action: () => Promise<void>) {
    if (busy) return
    setBusy(true)
    try { await action(); await useApp.getState().refresh() }
    catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    if (backendMode) {
      await run(async () => {
        if (editor === 'deck') {
          const saved = await http.saveDeck(String(form.get('name')))
          setParams({ deck: saved.id })
          setQueue(undefined)
        } else if (deck) await http.saveCard(deck.id, String(form.get('front')), String(form.get('back')), editing?.id)
        setEditor(undefined)
        notify(editor === 'deck' ? 'Deck created.' : 'Card saved.')
      })
      return
    }
    if (editor === 'deck') {
      const name = String(form.get('name')).trim()
      if (!name) return
      const id = newId()
      update((current) => ({ ...current, decks: [...current.decks, { id, name, cards: [] }] }))
      setParams({ deck: id }); setQueue(undefined)
    } else if (deck) {
      const front = String(form.get('front')).trim()
      const back = String(form.get('back')).trim()
      if (!front || !back) return
      const card = { id: editing?.id ?? newId(), front, back, due: editing?.due ?? day(), interval: editing?.interval ?? 0 }
      update((current) => ({ ...current, decks: current.decks.map((item) => item.id !== deck.id ? item : { ...item, cards: editing ? item.cards.map((entry) => entry.id === card.id ? card : entry) : [...item.cards, card] }) }))
    }
    setEditor(undefined)
    notify(editor === 'deck' ? 'Deck created.' : 'Card saved.')
  }
  function rate(rating: Rating) {
    if (!deck || !reviewing || !flipped) return
    if (backendMode) {
      const dispatch = submission.current?.card === reviewing.id ? submission.current : { id: newId(), card: reviewing.id, rating }
      void run(async () => {
        submission.current = dispatch
        await http.rateCard(deck.id, dispatch.card, dispatch.rating, dispatch.id)
        submission.current = undefined
        setIndex(index + 1)
        setFlipped(false)
      })
      return
    }
    const card = rateCard(reviewing, rating, new Date())
    update((current) => ({ ...current, decks: current.decks.map((item) => item.id !== deck.id ? item : { ...item, cards: item.cards.map((entry) => entry.id === card.id ? card : entry) }) }))
    setIndex(index + 1)
    setFlipped(false)
  }
  async function beginReview() {
    if (!deck || busy) return
    try {
      setBusy(true)
      const cards = backendMode ? await http.due(deck.id) : due
      setIndex(0); setFlipped(false); setQueue(cards.map((card) => card.id))
    } catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
  }
  async function generate(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!deck || busy) return
    setBusy(true)
    try {
      const generated = await http.generateFlashcards(deck.id, { conceptId: generateConceptId || undefined, count: generateCount })
      setDrafts(generated.map((card) => ({ ...card, selected: true })))
      setGenerateOpen(false)
    } catch (error) { notifyApiError(error) }
    finally { setBusy(false) }
  }
  function updateDraft(index: number, patch: Partial<Draft>) {
    setDrafts((current) => current?.map((item, i) => i === index ? { ...item, ...patch } : item))
  }
  async function confirmDrafts() {
    if (!deck || !drafts) return
    const items = drafts.filter((d) => d.selected && d.front.trim() && d.back.trim())
    if (!items.length) return
    await run(async () => {
      await http.confirmFlashcards(deck.id, items)
      setDrafts(undefined)
      notify(items.length === 1 ? t('1 card saved.') : t('{{count}} cards saved.', { count: items.length }))
    })
  }
  return <>
    <PageHeading title={t('Flashcards')} description={t('Review what’s due and space out the next review based on how well you remember.')} actions={<Button variant="primary" onClick={() => setEditor('deck')}><Plus size={17} /> {t('New deck')}</Button>} />
    <div className="split-layout document-layout">
       <Panel title={t('Your decks')}>{workspace.decks.length ? <div className="rows">{workspace.decks.map((item) => <button key={item.id} type="button" className="row library-button" aria-pressed={item.id === deck?.id} onClick={() => { setQueue(undefined); setParams({ deck: item.id }) }}><span className="row-label"><Layers size={18} />{item.name}</span><Pill>{t('{{count}} cards', { count: item.cards.length })}</Pill></button>)}</div> : <Empty title={t('Create a deck to get started')} />}</Panel>
       {deck && <Panel title={deck.name} subtitle={t('{{due}} due · {{total}} total', { due: due.length, total: deck.cards.length })} action={<div className="actions">
        {backendMode && <Button size="small" onClick={() => setGenerateOpen(true)}><Sparkles size={15} /> {t('Generate with AI')}</Button>}
        <Button size="small" onClick={() => { setEditing(undefined); setEditor('card') }}><Plus size={15} /> {t('Add card')}</Button>
      </div>}>
        {drafts ? <div className="stack">
          <p className="muted">{t('Review and edit before saving. Nothing here is saved yet.')}</p>
          {drafts.map((draft, draftIndex) => <div className="row" key={draftIndex}>
            <label style={{ display: 'flex', alignItems: 'flex-start', gap: 8 }}>
              <input type="checkbox" checked={draft.selected} onChange={(event) => updateDraft(draftIndex, { selected: event.target.checked })} />
              <span className="stack compact" style={{ flex: 1 }}>
                <input value={draft.front} maxLength={180} onChange={(event) => updateDraft(draftIndex, { front: event.target.value })} aria-label={t('Card front')} />
                <textarea value={draft.back} maxLength={350} onChange={(event) => updateDraft(draftIndex, { back: event.target.value })} aria-label={t('Card back')} />
              </span>
            </label>
          </div>)}
          <div className="actions">
            <Button variant="primary" disabled={busy || !drafts.some((d) => d.selected)} onClick={() => void confirmDrafts()}>{t('Save selected')}</Button>
            <Button variant="ghost" disabled={busy} onClick={() => setDrafts(undefined)}>{t('Discard')}</Button>
          </div>
        </div> : queue ? reviewing ? <div className="stack">
          <Progress value={Math.round(index / queue.length * 100)} label={t('Review progress')} />
          <button type="button" className="review-card" onClick={() => setFlipped(!flipped)} aria-pressed={flipped}>
            <span><Mascot state="reading" paused={workspace.preferences.motion}/><small>{flipped ? t('ANSWER') : t('CARD {{position}} OF {{total}}', { position: index + 1, total: queue.length })}</small><strong>{flipped ? reviewing.back : reviewing.front}</strong><span>{flipped ? t('Show prompt') : t('Flip to reveal')}</span></span>
          </button>
           <div className="actions">{ratings.map((rating) => <Button key={rating} variant={rating === 'Good' ? 'primary' : 'secondary'} disabled={!flipped || busy || (submission.current?.card === reviewing.id && submission.current.rating !== rating)} onClick={() => rate(rating)}>{t(rating)}</Button>)}</div>
          <Button variant="ghost" onClick={() => setQueue(undefined)}>{t('End review')}</Button>
        </div> : <Empty title={t('Review complete')} description={backendMode ? t('Cards rated Again return after about ten minutes.') : t('Cards rated Again stay due today. Other cards now have a future due date.')} action={<Button onClick={() => setQueue(undefined)}>{t('Back to deck')}</Button>} /> : <>
          <Button variant="primary" disabled={busy || (!backendMode && !due.length)} onClick={() => void beginReview()}><RotateCcw size={16} /> {t('Review due cards')}</Button>
           {deck.cards.length ? <div className="rows">{deck.cards.map((card) => <div className="row" key={card.id}><div><strong>{card.front}</strong><p>{isDue(card) ? t('Due now') : t('Due {{date}}', { date: displayDay(card.due) })}</p></div><Button size="icon" aria-label={t('Edit card: {{card}}', { card: card.front })} onClick={() => { setEditing(card); setEditor('card') }}><Pencil size={16} /></Button></div>)}</div> : <Empty title={t('No cards yet')} />}
        </>}
      </Panel>}
    </div>
    <Modal open={!!editor} onOpenChange={(open) => { if (!open) setEditor(undefined) }} title={editor === 'deck' ? t('New deck') : editing ? t('Edit card') : t('Add card')} description={t('Keep each card focused on one idea.')}>
      <form className="form-stack" onSubmit={save}>
        {editor === 'deck' ? <label>{t('Deck name')}<input name="name" required maxLength={65} /></label> : <><label>{t('Front')}<textarea name="front" required maxLength={180} defaultValue={editing?.front} /></label><label>{t('Back')}<textarea name="back" required maxLength={350} defaultValue={editing?.back} /></label></>}
         <Button type="submit" variant="primary" disabled={busy}>{t(editor === 'deck' ? 'Save deck' : 'Save card')}</Button>
      </form>
    </Modal>
    <Modal open={generateOpen} onOpenChange={setGenerateOpen} title={t('Generate flashcards with AI')} description={t('Review and edit the generated cards before saving - nothing is added to the deck until you confirm.')}>
      <form className="form-stack" onSubmit={generate}>
        <label>{t('How many cards?')}<input type="number" min={1} max={20} value={generateCount} onChange={(event) => setGenerateCount(Math.min(20, Math.max(1, Number(event.target.value) || 1)))} /></label>
        <label>{t('Focus on a concept (optional)')}<select value={generateConceptId} onChange={(event) => setGenerateConceptId(event.target.value)}>
          <option value="">{t('Any concept')}</option>
          {workspace.concepts.map((concept) => <option key={concept.id} value={concept.id}>{concept.name}</option>)}
        </select></label>
        <Button type="submit" variant="primary" disabled={busy}>{t('Generate')}</Button>
      </form>
    </Modal>
  </>
}
