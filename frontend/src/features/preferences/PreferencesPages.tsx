import { Contrast, Eye, Gauge, RotateCcw, Volume2 } from 'lucide-react'
import { useEffect, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { languages, usePreferences } from '../../app/preferences'
import { notifyApiError, useApp, useWorkspace } from '../../app/store'
import { Button, Modal, PageHeading, Panel, Pill } from '../../components/ui'
import type { Language, Preferences } from '../../domain/models'
import { backendMode, http } from '../../services/http'

const sample = 'Start with one concept. Read its definition, write an example in your own words, and check your understanding with a short practice question.'
function AccessibilityControls() {
  const { t } = useTranslation()
  const { preferences, set } = usePreferences()
  return <div className="form-stack">
    <label><Gauge size={16} /> {t('Font size')} · {preferences.font}%<input type="range" min={90} max={130} step={5} value={preferences.font} onChange={(event) => set({ font: Number(event.target.value) })} /></label>
    <label className="checkbox-row"><input type="checkbox" checked={preferences.contrast} onChange={(event) => set({ contrast: event.target.checked })} /><Contrast size={16} />{t('High contrast')}</label>
    <label className="checkbox-row"><input type="checkbox" checked={preferences.motion} onChange={(event) => set({ motion: event.target.checked })} />{t('Reduced motion')}</label>
    <label className="checkbox-row"><input type="checkbox" checked={preferences.spacing} onChange={(event) => set({ spacing: event.target.checked })} />{t('Reading-friendly spacing')}</label>
  </div>
}

export function AccessibilityPage() {
  const { t } = useTranslation()
  const { preferences } = usePreferences()
  const [reader, setReader] = useState(false)
  const [speechStatus, setSpeechStatus] = useState('')
  const [voices, setVoices] = useState<SpeechSynthesisVoice[]>([])
  const supported = 'speechSynthesis' in window && 'SpeechSynthesisUtterance' in window
  useEffect(() => {
    if (!supported) return
    const refresh = () => setVoices(window.speechSynthesis.getVoices())
    refresh()
    window.speechSynthesis.addEventListener('voiceschanged', refresh)
    return () => { window.speechSynthesis.removeEventListener('voiceschanged', refresh); window.speechSynthesis.cancel() }
  }, [supported])
  function speak() {
    if (!voices.length) return
    const voice = voices.find((item) => item.lang.toLowerCase().startsWith('en'))
    if (!voice) { setSpeechStatus('No English browser voice is available for this sample.'); return }
    const utterance = new SpeechSynthesisUtterance(sample)
    utterance.voice = voice
    utterance.lang = voice.lang
    utterance.onend = () => setSpeechStatus('Reading finished.')
    utterance.onerror = () => setSpeechStatus('The browser could not read this text.')
    window.speechSynthesis.cancel()
    window.speechSynthesis.speak(utterance)
    setSpeechStatus('Reading sample aloud…')
  }
  return <>
    <PageHeading eyebrow="LEARN YOUR WAY" title={t('Accessibility')} description="Adjust the workspace to support the way you read, focus and navigate." />
    <div className="split-layout">
      <Panel title="Display and reading preferences" subtitle="Changes apply across this browser."><AccessibilityControls /></Panel>
      <Panel title="Reading tools" subtitle="A simplified sample and browser text-to-speech.">
        <div className="reading-sample" lang="en"><h3>One concept at a time</h3><p>{sample}</p></div>
        <div className="actions"><Button onClick={() => setReader(true)}><Eye size={16} /> Simplified reader</Button><Button disabled={!voices.length} onClick={speak}><Volume2 size={16} />{t('Read aloud')}</Button>{supported && <Button variant="ghost" onClick={() => { window.speechSynthesis.cancel(); setSpeechStatus('Reading stopped.') }}>Stop</Button>}</div>
        <p className="muted" role="status">{speechStatus || (!supported ? 'Text-to-speech is unavailable in this browser.' : !voices.length ? 'No browser speech voices are currently available.' : `${voices.length} browser voices available.`)}</p>
        <Pill>Motion: {preferences.motion ? 'reduced' : 'system preference'}</Pill>
      </Panel>
    </div>
    <Modal open={reader} onOpenChange={setReader} title="Simplified reader" description="A distraction-free reading sample."><div className="reading-sample" lang="en"><h3>One concept at a time</h3><p>{sample}</p></div><Button disabled={!voices.length} onClick={speak}><Volume2 size={16} />{t('Read aloud')}</Button></Modal>
  </>
}

export function SettingsPage() {
  const { t } = useTranslation()
  const { preferences, set } = usePreferences()
  const workspace = useWorkspace()
  const { update, reset, notify } = useApp()
  const [confirm, setConfirm] = useState(false)
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const name = String(form.get('name')).trim()
    if (!name) return
    const profile = { name, goal: String(form.get('goal')).trim() }
    if (backendMode) {
      try { await http.profile(profile); await useApp.getState().refresh() }
      catch (error) { notifyApiError(error); return }
    } else update((current) => ({ ...current, profile }))
    notify('Profile preferences saved.')
  }
  return <>
    <PageHeading eyebrow="YOUR PREFERENCES" title={t('Settings')} description={backendMode ? 'Manage your profile, workspace preferences and private data.' : 'Manage your demo profile, workspace experience and local data.'} />
    <div className="overview-grid">
      <Panel title={backendMode ? 'Your profile' : 'Demo profile'} subtitle={backendMode ? 'Only you can access your learner profile.' : 'Use a fictional name. No account or credentials are created.'}>
        <form key={workspace.profile?.name ?? 'default'} className="form-stack" onSubmit={save}><label>{t('Name')}<input name="name" required maxLength={40} defaultValue={workspace.profile?.name ?? 'Alex Morgan'} /></label><label>Study goal<input name="goal" maxLength={120} defaultValue={workspace.profile?.goal ?? ''} /></label><Button variant="primary" type="submit">{t('Save')} preferences</Button></form>
      </Panel>
      <Panel title={t('Appearance')}><div className="form-stack"><label>{t('Language')}<select value={preferences.language} onChange={(event) => set({ language: event.target.value as Language })}>{languages.map((language) => <option key={language.code} value={language.code}>{language.name}</option>)}</select></label>
        <label>{t('Appearance')}<select value={preferences.theme} onChange={(event) => set({ theme: event.target.value as Preferences['theme'] })}><option value="light">{t('Light')}</option><option value="dark">{t('Dark')}</option></select></label>
        {backendMode && <form className="form-stack" key={preferences.timeZone} onSubmit={(event) => {
          event.preventDefault()
          const timeZone = String(new FormData(event.currentTarget).get('timeZone')).trim()
          try { new Intl.DateTimeFormat('en', { timeZone }); set({ timeZone }) }
          catch { notify('Enter a valid time zone, such as Asia/Baku or UTC.', 'error') }
        }}><label>Study time zone<input name="timeZone" required maxLength={100} defaultValue={preferences.timeZone ?? 'UTC'} /></label><Button type="submit" size="small">Save time zone</Button></form>}
        <label className="checkbox-row"><input type="checkbox" checked={preferences.notifications} onChange={(event) => set({ notifications: event.target.checked })} /> Show upcoming-deadline notifications</label></div>
      </Panel>
      <Panel title={t('Accessibility')}><AccessibilityControls /></Panel>
      {backendMode ? <Panel title="Private data"><Button variant="danger" onClick={() => setConfirm(true)}>Delete account</Button></Panel>
        : <Panel title="Demo data management" subtitle="Restore the initial fictional records and remove local workspace changes."><Button variant="danger" onClick={() => setConfirm(true)}><RotateCcw size={16} /> Reset demo data</Button></Panel>}
    </div>
    <Modal open={confirm} onOpenChange={setConfirm} title={backendMode ? 'Delete this account?' : 'Reset demo data?'} description={backendMode ? 'This permanently deletes your private learning data.' : 'This replaces local changes, including assessment history, preferences and your demo profile, with the starting fixtures.'}>
      {backendMode ? <form className="form-stack" onSubmit={(event) => {
        event.preventDefault()
        const password = String(new FormData(event.currentTarget).get('password'))
        void http.deleteAccount(password).then(() => { setConfirm(false); useApp.getState().signedOut() }, notifyApiError)
      }}><label>Confirm your password<input name="password" type="password" required autoComplete="current-password" /></label><Button type="submit" variant="danger">Delete my account</Button></form>
        : <div className="actions"><Button variant="danger" onClick={() => { useApp.getState().dismiss(); reset(); setConfirm(false) }}>Restore demo fixtures</Button><Button onClick={() => setConfirm(false)}>{t('Cancel')}</Button></div>}
    </Modal>
  </>
}
