import { Activity, Clock3, Database, Gauge, HardDrive, RefreshCw, ServerCog } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { AdminPageHeader, AdminPanel, Badge, PageState, StatCard, statusTone, useDateFormat, useDurationFormat, useNumberFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminHealthPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const duration = useDurationFormat()
  const health = useQuery({ queryKey: ['admin', 'health'], queryFn: adminApi.health, refetchInterval: 30_000 })
  return <>
    <AdminPageHeader title={t('System health')} description={t('Live readiness signals collected from the API process, PostgreSQL and the background workers.')}
      actions={<Button size="small" onClick={() => void health.refetch()} disabled={health.isFetching}><RefreshCw size={15} className={health.isFetching ? 'admin-spin' : undefined} />{t('Refresh')}</Button>} />
    <PageState loading={health.isLoading} error={health.error} onRetry={() => void health.refetch()}>
      {health.data && <div className="admin-stack">
        <div className={`admin-health-hero admin-health-${health.data.status}`}>
          <div><span className="admin-health-pulse" /><div><span>{t('Overall status')}</span><strong>{t(health.data.status === 'healthy' ? 'Healthy' : health.data.status === 'degraded' ? 'Degraded' : 'Unhealthy')}</strong></div></div>
          <div className="admin-health-meta"><span>{t('Environment')}: <strong>{health.data.environment}</strong></span><span>{t('Version')}: <strong>{health.data.version}</strong></span><span>{t('Uptime')}: <strong>{duration(health.data.uptimeSeconds)}</strong></span></div>
        </div>
        <div className="admin-stat-grid admin-stat-grid-4">
          <StatCard label={t('Database latency')} value={`${health.data.databaseLatencyMs.toFixed(1)} ms`} icon={Database} tone="blue" />
          <StatCard label={t('Applied migrations')} value={number(health.data.appliedMigrations)} hint={`${number(health.data.pendingMigrations)} ${t('Pending migrations').toLowerCase()}`} icon={ServerCog} tone={health.data.pendingMigrations > 0 ? 'amber' : 'green'} />
          <StatCard label={t('Managed memory')} value={`${number(health.data.managedMemoryMb)} MB`} icon={HardDrive} tone="violet" />
          <StatCard label={t('Backlogs')} value={number(health.data.documentBacklog + health.data.intelligenceBacklog + health.data.embeddingBacklog)} hint={`${number(health.data.documentBacklog)} / ${number(health.data.intelligenceBacklog)} / ${number(health.data.embeddingBacklog)}`} icon={Activity} tone="amber" />
        </div>
        <AdminPanel title={t('Checks')} subtitle={`${t('Generated')}: ${date(health.data.generatedAt)}`}>
          <ul className="admin-checks">
            {health.data.checks.map((check) => <li key={check.name}>
              <span className={`admin-check-dot admin-check-${check.status}`} aria-hidden="true" />
              <div><div className="admin-check-head"><strong>{check.name}</strong><Badge tone={statusTone(check.status)}>{check.status}</Badge></div><p>{check.detail}</p></div>
            </li>)}
          </ul>
        </AdminPanel>
        <div className="admin-grid-3">
          <AdminPanel title={t('Backlogs')}>
            <dl className="admin-metrics">
              <div><dt>{t('Documents')}</dt><dd>{number(health.data.documentBacklog)}</dd></div>
              <div><dt>{t('Intelligence analysis')}</dt><dd>{number(health.data.intelligenceBacklog)}</dd></div>
              <div><dt>{t('Embedded chunks')}</dt><dd>{number(health.data.embeddingBacklog)}</dd></div>
            </dl>
          </AdminPanel>
          <AdminPanel title={t('Database latency')}>
            <div className="admin-generated"><Gauge size={18} /><div><strong>{health.data.databaseLatencyMs.toFixed(1)} ms</strong><span>{t('Refresh')}</span></div></div>
            <p className="admin-muted">{number(health.data.appliedMigrations)} {t('Applied migrations').toLowerCase()} · {number(health.data.pendingMigrations)} {t('Pending migrations').toLowerCase()}</p>
          </AdminPanel>
          <AdminPanel title={t('Generated')}>
            <div className="admin-generated"><Clock3 size={18} /><div><strong>{date(health.data.generatedAt)}</strong><span>{t('Uptime')}: {duration(health.data.uptimeSeconds)}</span></div></div>
          </AdminPanel>
        </div>
      </div>}
    </PageState>
  </>
}
