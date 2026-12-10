import { motion } from 'framer-motion'
import { Layers, Pencil, Plus, RotateCcw } from 'lucide-react'
import { useRef, useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Empty, Modal, PageHeading, Panel, Pill, Progress } from '../../components/ui'
import { day, displayDay, newId, rateCard } from '../../domain/learning'
import type { Flashcard, Rating } from '../../domain/models'
import { backendMode, http } from '../../services/http'

const ratings: Rating[] = ['Again', 'Hard', 'Good', 'Easy']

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
  return <>
    <PageHeading eyebrow="PRACTICE ACTIVE RECALL" title={t('Flashcards')} description="Review what’s due and space out the next review based on how well you remember." actions={<Button variant="primary" onClick={() => setEditor('deck')}><Plus size={17} /> New deck</Button>} />
    <div className="split-layout document-layout">
      <Panel title="Your decks">{workspace.decks.length ? <div className="rows">{workspace.decks.map((item) => <button key={item.id} type="button" className="row library-button" aria-pressed={item.id === deck?.id} onClick={() => { setQueue(undefined); setParams({ deck: item.id }) }}><span className="row-label"><Layers size={18} />{item.name}</span><Pill>{item.cards.length} cards</Pill></button>)}</div> : <Empty title="Create a deck to get started" />}</Panel>
      {deck && <Panel title={deck.name} subtitle={`${due.length} due · ${deck.cards.length} total`} action={<Button size="small" onClick={() => { setEditing(undefined); setEditor('card') }}><Plus size={15} /> Add card</Button>}>
        {queue ? reviewing ? <div className="stack">
          <Progress value={Math.round(index / queue.length * 100)} label="Review progress" />
          <motion.button type="button" className="review-card" onClick={() => setFlipped(!flipped)} aria-pressed={flipped} animate={{ rotateY: flipped ? 180 : 0 }} transition={{ duration: workspace.preferences.motion ? 0 : 0.28 }}>
            <span className={flipped ? 'flip-content' : undefined}><small>{flipped ? 'ANSWER' : `CARD ${index + 1} OF ${queue.length}`}</small><strong>{flipped ? reviewing.back : reviewing.front}</strong><span>{flipped ? 'Show prompt' : 'Flip to reveal'}</span></span>
          </motion.button>
          <div className="actions">{ratings.map((rating) => <Button key={rating} variant={rating === 'Good' ? 'primary' : 'secondary'} disabled={!flipped || busy || (submission.current?.card === reviewing.id && submission.current.rating !== rating)} onClick={() => rate(rating)}>{rating}</Button>)}</div>
          <Button variant="ghost" onClick={() => setQueue(undefined)}>End review</Button>
        </div> : <Empty title="Review complete" description={backendMode ? 'Cards rated Again return after about ten minutes.' : 'Cards rated Again stay due today. Other cards now have a future due date.'} action={<Button onClick={() => setQueue(undefined)}>Back to deck</Button>} /> : <>
          <Button variant="primary" disabled={busy || (!backendMode && !due.length)} onClick={() => void beginReview()}><RotateCcw size={16} /> Review due cards</Button>
          {deck.cards.length ? <div className="rows">{deck.cards.map((card) => <div className="row" key={card.id}><div><strong>{card.front}</strong><p>{isDue(card) ? 'Due now' : `Due ${displayDay(card.due)}`}</p></div><Button size="icon" aria-label={`Edit card: ${card.front}`} onClick={() => { setEditing(card); setEditor('card') }}><Pencil size={16} /></Button></div>)}</div> : <Empty title="No cards yet" />}
        </>}
      </Panel>}
    </div>
    <Modal open={!!editor} onOpenChange={(open) => { if (!open) setEditor(undefined) }} title={editor === 'deck' ? 'New deck' : editing ? 'Edit card' : 'Add card'} description="Keep each card focused on one idea.">
      <form className="form-stack" onSubmit={save}>
        {editor === 'deck' ? <label>Deck name<input name="name" required maxLength={65} /></label> : <><label>Front<textarea name="front" required maxLength={180} defaultValue={editing?.front} /></label><label>Back<textarea name="back" required maxLength={350} defaultValue={editing?.back} /></label></>}
        <Button type="submit" variant="primary" disabled={busy}>Save {editor}</Button>
      </form>
    </Modal>
  </>
}
