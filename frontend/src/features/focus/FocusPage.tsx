import { Coffee, Pause, Play, RotateCcw, Timer } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useApp, useWorkspace } from '../../app/store'
import Mascot from '../../components/Mascot'
import { Button, Empty, PageHeading, Panel, Pill } from '../../components/ui'
import { day, displayDay, newId } from '../../domain/learning'

type Clock = { phase: 'study' | 'break'; remaining: number; ends?: number; id?: string; planned?: number }
const idle = (study: number): Clock => ({ phase: 'study', remaining: study * 60 })

export default function FocusPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const { update, notify } = useApp()
  const [study, setStudy] = useState(25)
  const [rest, setRest] = useState(5)
  const [energy, setEnergy] = useState('')
  const [clock, setClock] = useState<Clock>(() => idle(25))
  const { ends, id, phase, planned } = clock
  const history = workspace.study.filter((entry) => entry.kind === 'focus').sort((a, b) => b.at.localeCompare(a.at))
  const today = history.filter((entry) => day(new Date(entry.at)) === day())

  useEffect(() => {
    if (!ends || !id || !planned) return
    function tick() {
      if (!ends || !id || !planned) return
      const remaining = Math.max(0, Math.ceil((ends - Date.now()) / 1000))
      if (remaining > 0) {
        setClock((current) => current.remaining === remaining ? current : { ...current, remaining })
        return
      }
      if (phase === 'study') {
        update((current) => current.study.some((entry) => entry.id === id) ? current : {
          ...current, study: [{ id, title: 'Pomodoro focus session', minutes: planned, at: new Date(ends).toISOString(), kind: 'focus', energy: energy || undefined }, ...current.study],
        })
        notify(t('Focus session saved. Time for a break.'))
      }
      setClock(phase === 'study' ? { phase: 'break', remaining: rest * 60 } : idle(study))
    }
    const interval = window.setInterval(tick, 250)
    return () => window.clearInterval(interval)
  }, [ends, id, phase, planned, energy, rest, study, update, notify, t])

  function toggle() {
    if (clock.ends) setClock({ ...clock, ends: undefined, remaining: Math.max(1, Math.ceil((clock.ends - Date.now()) / 1000)) })
    else setClock({ ...clock, id: clock.id ?? newId(), planned: clock.planned ?? (clock.phase === 'study' ? study : rest), ends: Date.now() + clock.remaining * 1000 })
  }
  const time = `${String(Math.floor(clock.remaining / 60)).padStart(2, '0')}:${String(clock.remaining % 60).padStart(2, '0')}`
  return <>
    <PageHeading title={t('Focus Zone')} description={t('Make space for one thing at a time, with a short break between study blocks.')} />
    <div className="split-layout">
      <Panel className="focus-panel" title={t('Pomodoro timer')}>
        <div className="focus-clock"><span className="focus-mascot"><Mascot state={clock.phase === 'break' ? 'sleeping' : 'focus'} paused={workspace.preferences.motion}/></span><Pill tone="violet">{clock.phase === 'study' ? <Timer size={15} /> : <Coffee size={15} />} {clock.phase === 'study' ? t('Study block') : t('Break')}</Pill><div role="timer" aria-label={clock.phase === 'study' ? t('Study time remaining') : t('Break time remaining')}>{time}</div><p>{clock.phase === 'study' ? t('Pick a task and give it your full attention.') : t('Step away for a moment, then come back when you’re ready.')}</p><div className="actions"><Button variant="primary" onClick={toggle}>{clock.ends ? <Pause size={18} /> : <Play size={18} />}{clock.ends ? t('Pause') : clock.id ? t('Resume') : clock.phase === 'study' ? t('Start focus') : t('Start break')}</Button><Button onClick={() => setClock(clock.phase === 'study' ? idle(study) : { phase: 'break', remaining: rest * 60 })}><RotateCcw size={16} /> {t('Reset timer')}</Button></div></div>
      </Panel>
      <div className="stack">
        <Panel title={t('Timer settings')}><div className="form-stack">
          <div className="form-grid"><label>{t('Study minutes')}<select value={study} disabled={!!clock.id} onChange={(event) => { const minutes = Number(event.target.value); setStudy(minutes); if (clock.phase === 'study') setClock(idle(minutes)) }}>{Array.from({ length: 90 }, (_, index) => index + 1).map((n) => <option key={n}>{n}</option>)}</select></label><label>{t('Break minutes')}<select value={rest} disabled={!!clock.id} onChange={(event) => { const minutes = Number(event.target.value); setRest(minutes); if (clock.phase === 'break') setClock({ phase: 'break', remaining: minutes * 60 }) }}>{Array.from({ length: 30 }, (_, index) => index + 1).map((n) => <option key={n}>{n}</option>)}</select></label></div>
          <label>{t('Energy check-in (optional)')}<select value={energy} onChange={(event) => setEnergy(event.target.value)}><option value="">{t('Prefer not to say')}</option><option value={'Low'}>{t('Low')}</option><option value={'Steady'}>{t('Steady')}</option><option value={'High'}>{t('High')}</option></select></label>
        </div></Panel>
         <Panel title={t('Today’s focus')}><div className="between"><strong>{t('{{minutes}} min', { minutes: today.reduce((total, item) => total + item.minutes, 0) })}</strong><Pill tone="violet">{today.length === 1 ? t('1 session') : t('{{count}} sessions', { count: today.length })}</Pill></div></Panel>
      </div>
    </div>
    <Panel title={t('Session history')}>{history.length ? <div className="rows">{history.map((item) => <div key={item.id} className="row"><div><strong>{t(item.title)}</strong><p>{displayDay(item.at)}{item.energy && ` · ${t('Energy: {{energy}}', { energy: t(item.energy) })}`}</p></div><Pill>{t('{{minutes}} min', { minutes: item.minutes })}</Pill></div>)}</div> : <Empty title={t('No completed focus sessions')} />}</Panel>
  </>
}
