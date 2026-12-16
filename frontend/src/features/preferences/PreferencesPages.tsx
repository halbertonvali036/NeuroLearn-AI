import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Accessibility as AccessibilityIcon, Bell, Camera, Contrast, CreditCard, Eye, Gauge, Info, KeyRound, Languages as LanguagesIcon,
  Lock, LogOut, Mail, Palette, RotateCcw, Save, Send, ShieldCheck, Target, Trash2, User, Volume2,
} from 'lucide-react'
import { useEffect, useRef, useState, type ChangeEvent, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router-dom'
import { languages, usePreferences } from '../../app/preferences'
import { notifyApiError, useAccount, useApp, useWorkspace } from '../../app/store'
import { ProfileAvatar } from '../../components/Avatar'
import { Button, Modal, PageHeading, Panel, Pill } from '../../components/ui'
import { PlanPanel } from './PlanPanel'
import { displayDay } from '../../domain/learning'
import type { Language, Preferences } from '../../domain/models'
import { isTeacher } from '../../services/roles'
import { backendMode, http } from '../../services/http'

const appVersion = '1.0.0'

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
  const { t, i18n } = useTranslation()
  const { preferences } = usePreferences()
  const [reader, setReader] = useState(false)
  const [speechStatus, setSpeechStatus] = useState('')
  const [voices, setVoices] = useState<SpeechSynthesisVoice[]>([])
  const supported = 'speechSynthesis' in window && 'SpeechSynthesisUtterance' in window
  const language = i18n.resolvedLanguage ?? 'en'
  const voice = voices.find((item) => item.lang.toLowerCase().split('-')[0] === language)
  useEffect(() => {
    if (!supported) return
    const refresh = () => setVoices(window.speechSynthesis.getVoices())
    refresh()
    window.speechSynthesis.addEventListener('voiceschanged', refresh)
    return () => { window.speechSynthesis.removeEventListener('voiceschanged', refresh); window.speechSynthesis.cancel() }
  }, [supported])
  useEffect(() => {
    if (supported) window.speechSynthesis.cancel()
    setSpeechStatus('')
  }, [language, supported])
  function speak() {
    if (!voice) return
    const utterance = new SpeechSynthesisUtterance(t(sample))
    utterance.voice = voice
    utterance.lang = voice.lang
    utterance.onend = () => setSpeechStatus(t('Reading finished.'))
    utterance.onerror = () => setSpeechStatus(t('The browser could not read this text.'))
    window.speechSynthesis.cancel()
    window.speechSynthesis.speak(utterance)
    setSpeechStatus(t('Reading sample aloud…'))
  }
  return <>
    <PageHeading title={t('Accessibility')} description={t('Adjust the workspace to support the way you read, focus and navigate.')} />
    <div className="split-layout">
      <Panel title={t('Display and reading preferences')} subtitle={t('Changes apply across this browser.')}><AccessibilityControls /></Panel>
      <Panel title={t('Reading tools')} subtitle={t('A simplified sample and browser text-to-speech.')}>
         <div className="reading-sample" lang={language}><h3>{t('One concept at a time')}</h3><p>{t(sample)}</p></div>
         <div className="actions"><Button onClick={() => setReader(true)}><Eye size={16} /> {t('Simplified reader')}</Button><Button disabled={!voice} onClick={speak}><Volume2 size={16} />{t('Read aloud')}</Button>{voice && <Button variant="ghost" onClick={() => { window.speechSynthesis.cancel(); setSpeechStatus(t('Reading stopped.')) }}>{t('Stop')}</Button>}</div>
         <p className="muted" role="status">{speechStatus || (!supported ? t('Text-to-speech is unavailable in this browser.') : !voice ? t('No browser voice is available for this language.') : '')}</p>
        <Pill>{t('Motion: {{state}}', { state: preferences.motion ? t('reduced') : t('system preference') })}</Pill>
      </Panel>
    </div>
     <Modal open={reader} onOpenChange={setReader} title={t('Simplified reader')} description={t('A distraction-free reading sample.')}><div className="reading-sample" lang={language}><h3>{t('One concept at a time')}</h3><p>{t(sample)}</p></div><Button disabled={!voice} onClick={speak}><Volume2 size={16} />{t('Read aloud')}</Button></Modal>
  </>
}

const sections = [
  { id: 'account', label: 'Account and Profile', icon: User },
  { id: 'plan', label: 'Plan and usage', icon: CreditCard },
  { id: 'security', label: 'Security', icon: ShieldCheck },
  { id: 'appearance', label: 'Appearance', icon: Palette },
  { id: 'language', label: 'Language and Region', icon: LanguagesIcon },
  { id: 'notifications', label: 'Notifications', icon: Bell },
  { id: 'learning', label: 'Learning Preferences', icon: Target },
  { id: 'accessibility', label: 'Accessibility', icon: AccessibilityIcon },
  { id: 'privacy', label: 'Privacy and Data', icon: Lock },
  { id: 'about', label: 'About and Support', icon: Info },
]

function ChangePasswordForm() {
  const { t } = useTranslation()
  const { notify } = useApp()
  const mutation = useMutation({
    mutationFn: ({ current, next }: { current: string; next: string }) => http.changePassword(current, next),
    onSuccess: () => { useApp.getState().signedOut(); notify(t('Password changed. Please sign in again.')) },
    onError: notifyApiError,
  })
  return <form className="form-stack" onSubmit={(event) => {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const next = String(form.get('next'))
    if (next !== String(form.get('confirm'))) { notify(t('Passwords do not match.'), 'error'); return }
    mutation.mutate({ current: String(form.get('current')), next })
  }}>
    <label>{t('Current password')}<input name="current" type="password" required autoComplete="current-password" /></label>
    <label>{t('New password')}<input name="next" type="password" required minLength={12} autoComplete="new-password" /></label>
    <label>{t('Confirm new password')}<input name="confirm" type="password" required minLength={12} autoComplete="new-password" /></label>
    <Button variant="primary" type="submit" disabled={mutation.isPending}><KeyRound size={16} /> {t('Change password')}</Button>
  </form>
}

function SessionsPanel() {
  const { t, i18n } = useTranslation()
  const { notify } = useApp()
  const queryClient = useQueryClient()
  const account = useAccount()
  const queryKey = ['profile-sessions', account?.userId]
  const sessions = useQuery({ queryKey, queryFn: http.profileSessions, staleTime: 0, refetchOnWindowFocus: true })
  const formatter = new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'medium' })
  const revoke = useMutation({
    mutationFn: async (id?: string) => {
      if (id) await http.revokeSession(id)
      else await http.revokeOtherSessions()
    },
    onSuccess: async (_, id) => {
      await queryClient.invalidateQueries({ queryKey })
      notify(id ? t('Session ended.') : t('Signed out of other sessions.'))
    },
    onError: notifyApiError,
  })
  return <div className="form-stack">
    <div className="between"><strong>{t('Active sessions')} · {sessions.data?.length ?? '—'}</strong>
      <Button size="small" onClick={() => void sessions.refetch()} disabled={sessions.isFetching || revoke.isPending}>{t('Refresh')}</Button>
    </div>
    {sessions.isError && <p role="alert">{t('Could not load sessions.')}</p>}
    {sessions.data?.map((session) => <div key={session.id}>
      <div className="between">
        <strong>{session.current ? t('Current session') : t('Other session')}</strong>
        {!session.current && <Button size="small" onClick={() => revoke.mutate(session.id)} disabled={revoke.isPending}>{t('End session')}</Button>}
      </div>
      <p className="muted">{t('Signed in')} · {formatter.format(new Date(session.startedAt))}</p>
      {session.lastIssuedAt !== session.startedAt && <p className="muted">{t('Last refreshed')} · {formatter.format(new Date(session.lastIssuedAt))}</p>}
      <p className="muted">{t('Expires')} · {formatter.format(new Date(session.expiresAt))}</p>
    </div>)}
    <Button onClick={() => revoke.mutate(undefined)} disabled={revoke.isPending || !sessions.data?.some((session) => !session.current)}><LogOut size={16} /> {t('Sign out of other sessions')}</Button>
  </div>
}

function FeedbackForm() {
  const { t } = useTranslation()
  const { notify } = useApp()
  const form = useRef<HTMLFormElement>(null)
  const mutation = useMutation({
    mutationFn: (input: { category: 'general' | 'bug' | 'content' | 'ai' | 'account'; subject: string; message: string; rating?: number }) =>
      http.submitFeedback(input.category, input.subject, input.message, input.rating),
    onSuccess: () => { form.current?.reset(); notify(t('Thanks — your feedback was sent to the team.')) },
    onError: notifyApiError,
  })
  return <form ref={form} className="form-stack" onSubmit={(event) => {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    const rating = String(data.get('rating'))
    mutation.mutate({
      category: data.get('category') as 'general' | 'bug' | 'content' | 'ai' | 'account',
      subject: String(data.get('subject')).trim(), message: String(data.get('message')).trim(),
      rating: rating ? Number(rating) : undefined,
    })
  }}>
    <label>{t('Category')}<select name="category" defaultValue="general">
      <option value="general">{t('General')}</option><option value="bug">{t('Bug')}</option>
      <option value="content">{t('Content')}</option><option value="ai">AI</option><option value="account">{t('Account')}</option>
    </select></label>
    <label>{t('Feedback subject')}<input name="subject" required minLength={3} maxLength={140} /></label>
    <label>{t('Message')}<textarea name="message" required minLength={3} maxLength={2000} rows={4} /></label>
    <label>{t('Rating (optional)')}<select name="rating" defaultValue=""><option value="">—</option>{[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{n}</option>)}</select></label>
    <Button variant="primary" type="submit" disabled={mutation.isPending}><Send size={16} /> {t('Send')}</Button>
  </form>
}

function AvatarControls() {
  const { t } = useTranslation()
  const { notify } = useApp()
  const workspace = useWorkspace()
  const input = useRef<HTMLInputElement>(null)
  const [error, setError] = useState('')
  const upload = useMutation({
    mutationFn: (file: File) => http.uploadAvatar(file),
    onSuccess: async () => { setError(''); await useApp.getState().refresh(); notify(t('Profile picture updated.')) },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The upload could not be completed.')),
  })
  const remove = useMutation({
    mutationFn: http.deleteAvatar,
    onSuccess: async () => { setError(''); await useApp.getState().refresh(); notify(t('Profile picture removed.')) },
    onError: (failure) => setError(failure instanceof Error ? failure.message : t('The request could not be completed.')),
  })
  const busy = upload.isPending || remove.isPending
  function choose(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0]
    event.target.value = ''
    if (!file) return
    setError('')
    if (file.size > 2 * 1024 * 1024) { setError(t('Profile pictures must be 2 MB or smaller.')); return }
    upload.mutate(file)
  }
  return <div className="avatar-editor">
    <input ref={input} type="file" accept="image/png,image/jpeg,image/webp" hidden onChange={choose} aria-label={t('Choose a profile picture')} />
    <div className="actions">
      <Button size="small" onClick={() => input.current?.click()} disabled={busy}><Camera size={15} />{upload.isPending ? t('Uploading…') : t('Upload picture')}</Button>
      {workspace.profile?.hasAvatar && <Button size="small" variant="ghost" onClick={() => remove.mutate()} disabled={busy}><Trash2 size={15} />{t('Remove picture')}</Button>}
    </div>
    <p className="muted">{t('PNG, JPEG or WebP, up to 2 MB and between 16 and 4096 pixels per side. Other signed-in users can see your picture.')}</p>
    {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
  </div>
}

export function SettingsPage() {
  const { t } = useTranslation()
  const { preferences, set } = usePreferences()
  const workspace = useWorkspace()
  const account = useAccount()
  const { update, reset, notify } = useApp()
  const location = useLocation()
  const [confirm, setConfirm] = useState(false)
  useEffect(() => {
    if (!location.hash) return
    document.getElementById(location.hash.slice(1))?.scrollIntoView({ block: 'start' })
  }, [location.hash])
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const name = String(form.get('name')).trim()
    if (name.length < 2) { notify(t('Enter at least two characters for your name.'), 'error'); return }
    const profile = {
      name, goal: String(form.get('goal')).trim(), biography: String(form.get('biography')).trim(),
      educationLevel: String(form.get('educationLevel')).trim(),
    }
    if (backendMode) {
      try { await http.profile(profile); await useApp.getState().refresh() }
      catch (error) { notifyApiError(error); return }
    } else update((current) => ({ ...current, profile }))
    notify(t('Profile saved.'))
  }
  const profile = workspace.profile?.name || (backendMode ? t('Student workspace') : 'Alex Morgan')
  const initials = profile.trim().split(/\s+/).slice(0, 2).map((part) => part.charAt(0).toUpperCase()).join('')
  const role = backendMode ? t(account && isTeacher(account) ? 'Teacher' : 'Student') : t('Demo student')
  return <>
    <PageHeading title={t('Settings')} description={backendMode ? t('Manage your profile, workspace preferences and private data.') : t('Manage your demo profile, workspace experience and local data.')} />
    <div className="settings-layout">
      <nav className="settings-nav" aria-label={t('Settings')}>
        {sections.map(({ id, label, icon: Icon }) => <a key={id} href={`#${id}`}><Icon size={16} strokeWidth={1.75} />{t(label)}</a>)}
      </nav>
      <div className="stack settings-content">

        <section id="account" className="settings-section"><Panel title={t('Account and Profile')} subtitle={backendMode ? t('Only you can access your learner profile.') : t('Use a fictional name. No account or credentials are created.')}>
          <div className="settings-identity"><ProfileAvatar className="settings-avatar" userId={account?.userId} name={profile} hasAvatar={workspace.profile?.hasAvatar} version={workspace.profile?.avatarVersion} fallback={initials || <User size={16} />} />
            <div><strong>{profile}</strong><Pill>{role}</Pill></div></div>
          {backendMode && <AvatarControls />}
          <form key={workspace.profile?.name ?? 'default'} className="form-stack" onSubmit={save}>
            <label>{t('Name')}<input name="name" required minLength={2} maxLength={40} defaultValue={workspace.profile?.name ?? (backendMode ? '' : 'Alex Morgan')} /></label>
            <label>{t('Biography')}<textarea name="biography" rows={3} maxLength={500} defaultValue={workspace.profile?.biography ?? ''} /></label>
            <label>{t('Education level')}<input name="educationLevel" list="education-levels" maxLength={80} defaultValue={workspace.profile?.educationLevel ?? ''} /></label>
            <datalist id="education-levels">{['Primary school', 'Middle school', 'High school', 'Vocational training', 'Undergraduate', 'Postgraduate', 'Independent learner'].map((level) => <option key={level} value={t(level)} />)}</datalist>
            <label>{t('Study goal')}<input name="goal" maxLength={120} defaultValue={workspace.profile?.goal ?? ''} /></label>
            {workspace.profile?.email && <label>{t('Email address')}<input value={workspace.profile.email} disabled /></label>}
            {workspace.profile?.createdAt && <p className="muted"><Mail size={13} /> {t('Member since')} {displayDay(workspace.profile.createdAt, { year: 'numeric', month: 'long', day: 'numeric' })}</p>}
            <Button variant="primary" type="submit"><Save size={16} /> {t('Save profile')}</Button>
          </form>
        </Panel></section>

        <section id="plan" className="settings-section"><PlanPanel /></section>

        <section id="security" className="settings-section"><Panel title={t('Security')}>
          {backendMode ? <div className="stack">
            <ChangePasswordForm />
            <SessionsPanel />
          </div> : <p className="muted">{t('Security settings are available for real accounts only.')}</p>}
        </Panel></section>

        <section id="appearance" className="settings-section"><Panel title={t('Appearance')}><div className="form-stack">
          <label>{t('Appearance')}<select value={preferences.theme} onChange={(event) => set({ theme: event.target.value as Preferences['theme'] })}>
            <option value="light">{t('Light')}</option><option value="dark">{t('Dark')}</option><option value="system">{t('System')}</option>
          </select></label>
          <label className="checkbox-row"><input type="checkbox" checked={preferences.sidebarCompact} onChange={(event) => set({ sidebarCompact: event.target.checked })} /> {t('Compact sidebar')}</label>
          <label className="checkbox-row"><input type="checkbox" checked={preferences.motion} onChange={(event) => set({ motion: event.target.checked })} /> {t('Reduced motion')}</label>
        </div></Panel></section>

        <section id="language" className="settings-section"><Panel title={t('Language and Region')}><div className="form-stack">
          <label>{t('Language')}<select value={preferences.language} onChange={(event) => set({ language: event.target.value as Language })}>
            {languages.map((language) => <option key={language.code} value={language.code}>{language.name}</option>)}
          </select></label>
          {backendMode && <form className="form-stack" key={preferences.timeZone} onSubmit={(event) => {
            event.preventDefault()
            const timeZone = String(new FormData(event.currentTarget).get('timeZone')).trim()
            try { new Intl.DateTimeFormat('en', { timeZone }); set({ timeZone }) }
            catch { notify(t('Enter a valid time zone, such as Asia/Baku or UTC.'), 'error') }
          }}><label>{t('Study time zone')}<input name="timeZone" required maxLength={100} defaultValue={preferences.timeZone ?? 'UTC'} /></label><Button type="submit" size="small">{t('Save time zone')}</Button></form>}
          <p className="muted">{t('Regional number and date formatting isn’t available yet — dates currently follow your selected language.')}</p>
        </div></Panel></section>

        <section id="notifications" className="settings-section"><Panel title={t('Notifications')}><div className="form-stack">
          <label className="checkbox-row"><input type="checkbox" checked={preferences.notifications} onChange={(event) => set({ notifications: event.target.checked })} /> {t('Deadline notifications')}</label>
          <label className="checkbox-row"><input type="checkbox" checked={preferences.studyReminders} onChange={(event) => set({ studyReminders: event.target.checked })} /> {t('Study reminders')}</label>
          <label className="checkbox-row"><input type="checkbox" checked={preferences.examReminders} onChange={(event) => set({ examReminders: event.target.checked })} /> {t('Exam reminders')}</label>
          <label className="checkbox-row"><input type="checkbox" checked={preferences.planNotifications} onChange={(event) => set({ planNotifications: event.target.checked })} /> {t('Study plan notifications')}</label>
          <label className="checkbox-row"><input type="checkbox" checked={preferences.announcements} onChange={(event) => set({ announcements: event.target.checked })} /> {t('Platform announcements')}</label>
        </div></Panel></section>

        <section id="learning" className="settings-section"><Panel title={t('Learning Preferences')}><div className="form-stack">
           <label>{t('Preferred study duration')} · {t('{{minutes}} min', { minutes: preferences.preferredStudyMinutes })}<input type="range" min={5} max={180} step={5} value={preferences.preferredStudyMinutes} onChange={(event) => set({ preferredStudyMinutes: Number(event.target.value) })} /></label>
          <p className="muted">{t('Used as the default length for new Focus Zone sessions.')}</p>
          <p className="muted">{t('Daily study goals are managed from the Overview page.')}</p>
          <p className="muted">{t('The AI Tutor replies in the language selected above.')}</p>
          <p className="muted">{t('Adjustable explanation detail isn’t available yet.')}</p>
        </div></Panel></section>

        <section id="accessibility" className="settings-section"><Panel title={t('Accessibility')}>
          <AccessibilityControls />
          <p className="muted"><Link to="/app/accessibility">{t('Reading tools and text-to-speech')}</Link></p>
        </Panel></section>

        <section id="privacy" className="settings-section">
          {backendMode ? <Panel title={t('Privacy and Data')}>
            <p className="muted">{t('Exporting your data isn’t available yet.')}</p>
            <Button variant="danger" onClick={() => setConfirm(true)}>{t('Delete account')}</Button>
          </Panel>
            : <Panel title={t('Privacy and Data')} subtitle={t('Restore the initial fictional records and remove local workspace changes.')}>
              <p className="muted">{t('Exporting your data isn’t available yet.')}</p>
              <Button variant="danger" onClick={() => setConfirm(true)}><RotateCcw size={16} /> {t('Reset demo data')}</Button>
            </Panel>}
        </section>

        <section id="about" className="settings-section"><Panel title={t('About and Support')}><div className="stack">
          <p>{t('Application version')}: <Pill>{appVersion}</Pill></p>
          <p className="muted">{t('Privacy policy and terms of service are not published yet.')}</p>
          {backendMode ? <div><h3>{t('Help and support')}</h3><FeedbackForm /></div>
            : <p className="muted">{t('Feedback requires a signed-in account.')}</p>}
        </div></Panel></section>

      </div>
    </div>
    <Modal open={confirm} onOpenChange={setConfirm} title={backendMode ? t('Delete this account?') : t('Reset demo data?')} description={backendMode ? t('This permanently deletes your private learning data.') : t('This replaces local changes, including assessment history, preferences and your demo profile, with the starting fixtures.')}>
      {backendMode ? <form className="form-stack" onSubmit={(event) => {
        event.preventDefault()
        const password = String(new FormData(event.currentTarget).get('password'))
        void http.deleteAccount(password).then(() => { setConfirm(false); useApp.getState().signedOut() }, notifyApiError)
      }}><label>{t('Confirm your password')}<input name="password" type="password" required autoComplete="current-password" /></label><Button type="submit" variant="danger">{t('Delete my account')}</Button></form>
        : <div className="actions"><Button variant="danger" onClick={() => { useApp.getState().dismiss(); reset(); setConfirm(false) }}>{t('Restore demo fixtures')}</Button><Button onClick={() => setConfirm(false)}>{t('Cancel')}</Button></div>}
    </Modal>
  </>
}
