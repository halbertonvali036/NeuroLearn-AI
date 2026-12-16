import { Bot, Coins, Gauge, RefreshCw, ShieldCheck } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { AdminPageHeader, AdminPanel, Badge, PageState, StatCard, statusTone, useNumberFormat, usePrefersReducedMotion } from './components'
import { useAdminT } from './i18n'

export default function AdminAiPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const reducedMotion = usePrefersReducedMotion()
  const [days, setDays] = useState(30)
  const health = useQuery({ queryKey: ['admin', 'providers', days], queryFn: () => adminApi.providerHealth(days) })
  const usage = useQuery({ queryKey: ['admin', 'ai', days], queryFn: () => adminApi.aiUsage(days) })
  return <>
    <AdminPageHeader title={t('AI management')} description={t('Usage, failure rate and provider readiness recorded by the AI orchestrator. Credentials and provider pricing are never exposed.')}
      actions={<>
        <select value={days} aria-label={t('Filter')} onChange={(event) => setDays(Number(event.target.value))}>
          {[7, 14, 30, 60, 90].map((value) => <option key={value} value={value}>{value} {t('days')}</option>)}
        </select>
        <Button size="small" onClick={() => { void usage.refetch(); void health.refetch() }} disabled={usage.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>
      </>} />
    <PageState loading={usage.isLoading} error={usage.error} onRetry={() => void usage.refetch()}>
      {usage.data && <div className="admin-stack">
        <div className="admin-stat-grid admin-stat-grid-4">
          <StatCard label={t('Requests in range')} value={number(usage.data.totalRequests)} hint={`${usage.data.days} ${t('days')}`} icon={Gauge} tone="violet" />
          <StatCard label={t('Succeeded')} value={number(usage.data.succeeded)} icon={ShieldCheck} tone="green" />
          <StatCard label={t('Failed')} value={number(usage.data.failed)} icon={Bot} tone={usage.data.failed > 0 ? 'rose' : 'green'} />
          <StatCard label={t('Input tokens')} value={number(usage.data.inputTokens)} hint={`${number(usage.data.outputTokens)} ${t('Output tokens').toLowerCase()}`} icon={Coins} tone="blue" />
        </div>

        <div className="admin-provider-grid">
          {usage.data.providers.map((provider) => {
            const stats = health.data?.find(row => row.name === provider.name)
            return <AdminPanel key={provider.name} className="admin-provider">
            <div className="admin-provider-head"><span className={`admin-provider-dot ${provider.configured ? 'configured' : 'missing'}`} /><h2>{provider.name}</h2>
              <Badge tone={provider.configured ? 'green' : 'red'}>{provider.configured ? t('Configured') : t('Not configured')}</Badge></div>
            <p>{t('Streaming')}: {provider.streaming ? t('Yes') : t('No')} · {t('Embeddings')}: {provider.embeddings ? t('Yes') : t('No')}</p>
            {stats && <p>{t(stats.enabled ? stats.circuit : 'Disabled')} · {stats.meanMs == null ? '—' : `${number(Math.round(stats.meanMs))} ms`} · {number(stats.rateLimited)} {t('Rate limited')}</p>}
          </AdminPanel>})}
          {usage.data.providers.length === 0 && <AdminPanel><p className="admin-muted">{t('No data yet')}</p></AdminPanel>}
        </div>

        <AdminPanel title={t('Daily volume')} subtitle={`${t('Requests in range')}: ${number(usage.data.totalRequests)} · ${t('Configuration limit')}: ${number(usage.data.activeConfigDailyLimit)} ${t('requests per user per day')}`}>
           {usage.data.byDay.length === 0 ? <p className="admin-muted">{t('No data yet')}</p> : <div className="admin-chart"><ResponsiveContainer width="100%" height="100%" minWidth={0}>
               <AreaChart data={usage.data.byDay} accessibilityLayer margin={{ top: 8, right: 12, left: -18, bottom: 0 }}>
                <defs><linearGradient id="admin-ai-fill" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="var(--chart)" stopOpacity={0.35} /><stop offset="100%" stopColor="var(--chart)" stopOpacity={0.02} /></linearGradient></defs>
                <CartesianGrid vertical={false} stroke="var(--border)" strokeDasharray="4 5" />
                <XAxis dataKey="date" axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 12 }} minTickGap={18} />
                <YAxis axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 12 }} allowDecimals={false} />
                 <Tooltip cursor={{ stroke: 'var(--border-highlight)', strokeDasharray: '3 4' }} contentStyle={{ background: 'var(--surface)', border: '1px solid var(--border)', borderRadius: 8, color: 'var(--text)' }} />
                <Area type="monotone" dataKey="requests" stroke="var(--chart)" fill="url(#admin-ai-fill)" strokeWidth={2} name={t('Requests in range')} isAnimationActive={!reducedMotion} animationDuration={760} animationEasing="ease-out" />
                <Area type="monotone" dataKey="failed" stroke="var(--red)" fill="transparent" strokeWidth={1.5} name={t('Failed')} isAnimationActive={!reducedMotion} animationDuration={900} animationEasing="ease-out" />
              </AreaChart>
             </ResponsiveContainer></div>}
        </AdminPanel>

        <div className="admin-stack">
          <AdminPanel title={t('Usage by model')}>
            <div className="admin-table-wrap"><table className="admin-table compact">
               <thead><tr><th>{t('Model')}</th><th>{t('Requests in range')}</th><th>{t('Failed')}</th><th>{t('Input tokens')}</th><th>{t('Output tokens')}</th></tr></thead>
              <tbody>{usage.data.byModel.map((row) => <tr key={`${row.provider}-${row.model}`}>
                <td><strong>{row.provider}</strong><span className="admin-table-note">{row.model}</span></td>
                <td>{number(row.requests)}</td><td>{number(row.failed)}</td><td>{number(row.inputTokens)}</td><td>{number(row.outputTokens)}</td>
              </tr>)}</tbody>
            </table>{usage.data.byModel.length === 0 && <p className="admin-muted">{t('No data yet')}</p>}</div>
          </AdminPanel>
          <AdminPanel title={t('Requests by status')}>
            <div className="admin-table-wrap"><table className="admin-table compact">
              <thead><tr><th>{t('Status')}</th><th>{t('Requests in range')}</th><th>{t('Failed')}</th></tr></thead>
              <tbody>{usage.data.byStatus.map((row) => <tr key={`${row.provider}-${row.model}`}>
                <td><strong>{row.provider}</strong><span className="admin-table-note">{row.model}</span></td><td>{number(row.requests)}</td><td>{number(row.failed)}</td>
              </tr>)}</tbody>
            </table>{usage.data.byStatus.length === 0 && <p className="admin-muted">{t('No data yet')}</p>}</div>
          </AdminPanel>
        </div>

        <p className="admin-disclaimer">{t('Cost tracking is not configured. The platform reports only token usage recorded in the database; no provider price is inferred.')}</p>
        <div className="admin-badges">{usage.data.byStatus.map((row) => <Badge key={`${row.provider}-${row.model}`} tone={statusTone(row.model.split(' · ').pop() || '')}>{row.model}</Badge>)}</div>
      </div>}
    </PageState>
  </>
}
