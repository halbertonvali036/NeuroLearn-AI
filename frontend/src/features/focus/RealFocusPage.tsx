import { useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { notifyApiError, useApp } from '../../app/store'
import Mascot from '../../components/Mascot'
import { Button, Empty, ErrorState, PageHeading, Panel, Pill, Skeleton } from '../../components/ui'
import { displayDay } from '../../domain/learning'
import { http, type FocusStatus } from '../../services/http'

export default function RealFocusPage() {
  const { t } = useTranslation()
  const paused = useApp((state) => state.workspace.preferences.motion)
  const defaultMinutes = useApp((state) => state.workspace.preferences.preferredStudyMinutes)
  const [minutes, setMinutes] = useState(defaultMinutes)
  const [energy, setEnergy] = useState('')
  const [now, setNow] = useState(Date.now)
  const [rest, setRest] = useState(5)
  const [breakEnd, setBreakEnd] = useState<number>()
  const history = useQuery({ queryKey: ['focus'], queryFn: http.focus, staleTime: 0 })
  const active = history.data?.sessions.find((session) => session.status === 'running' || session.status === 'paused')
  const command = useMutation({
    mutationFn: (status: FocusStatus | 'start') => status === 'start' ? http.startFocus(minutes, energy || undefined) : http.setFocus(active!.id, status),
    onSuccess: async () => { await Promise.all([history.refetch(), useApp.getState().refresh()]) },
    onError: notifyApiError,
  })
  useEffect(() => {
    if (active?.status !== 'running' && !breakEnd) return
    const timer = window.setInterval(() => setNow(Date.now()), 250)
    return () => window.clearInterval(timer)
  }, [active?.status, breakEnd])
  if (history.isPending) return <Skeleton label="Loading focus sessions" />
  if (history.isError) return <ErrorState message="Could not load your focus sessions." retry={() => void history.refetch()} />
  const elapsed = active?.runningSince ? Math.floor(Math.max(0, now - Date.parse(active.runningSince)) / 1000) : 0
  const seconds = active ? Math.max(0, active.plannedMinutes * 60 - active.activeSeconds - elapsed)
    : breakEnd ? Math.max(0, Math.ceil((breakEnd - now) / 1000)) : minutes * 60
  const time = `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`
  const completed = history.data.sessions.filter((session) => session.status === 'completed')
  return <>
    <PageHeading eyebrow="PROTECT YOUR ATTENTION" title={t('Focus Zone')} description="Work in focused study blocks and take a short break when you finish." />
    <div className="split-layout"><Panel title="Pomodoro timer" className="focus-panel">
      <div className="focus-clock"><span className="focus-mascot"><Mascot state={breakEnd ? 'sleeping' : 'focus'} paused={paused}/></span><Pill tone="violet">{active?.status === 'paused' ? 'Paused' : breakEnd ? 'Break' : 'Study block'}</Pill>
        <div role="timer" aria-label="Time remaining">{time}</div>
        <div className="actions">
          {active ? <>
            <Button variant="primary" disabled={command.isPending} onClick={() => command.mutate(seconds === 0 ? 'completed' : active.status === 'running' ? 'paused' : 'running')}>{seconds === 0 ? 'Save completed session' : active.status === 'running' ? 'Pause' : 'Resume'}</Button>
            <Button disabled={command.isPending} onClick={() => command.mutate('cancelled')}>Cancel session</Button>
          </> : breakEnd ? <Button onClick={() => setBreakEnd(undefined)}>{seconds ? 'End break' : 'Return to study'}</Button> : <>
            <Button variant="primary" disabled={command.isPending} onClick={() => command.mutate('start')}>Start focus</Button>
            {completed.length > 0 && <Button onClick={() => { const date = Date.now(); setNow(date); setBreakEnd(date + rest * 60_000) }}>Start break</Button>}
          </>}
        </div>
      </div>
    </Panel><div className="stack"><Panel title="Timer settings">
      <div className="form-stack"><div className="form-grid">
        <label>Study minutes<input type="number" min={1} max={90} value={minutes} disabled={!!active} onChange={(event) => setMinutes(Math.max(1, Math.min(90, event.target.valueAsNumber || 1)))} /></label>
        <label>Break minutes<input type="number" min={1} max={30} value={rest} disabled={!!breakEnd} onChange={(event) => setRest(Math.max(1, Math.min(30, event.target.valueAsNumber || 1)))} /></label>
      </div><label>Energy check-in (optional)<select value={energy} disabled={!!active} onChange={(event) => setEnergy(event.target.value)}><option value="">Prefer not to say</option><option>Low</option><option>Steady</option><option>High</option></select></label></div>
    </Panel><Panel title="Focus statistics"><p>{history.data.todayMinutes} min today · {history.data.weekMinutes} min in the last 7 days</p></Panel></div></div>
    <Panel title="Session history">{completed.length ? <div className="rows">{completed.map((session) => <div className="row" key={session.id}>
      <span>{displayDay(session.finishedAt ?? session.at)}{session.energy && ` · Energy: ${session.energy}`}</span><Pill>{session.plannedMinutes} min</Pill>
    </div>)}</div> : <Empty title="No completed focus sessions" />}</Panel>
  </>
}
