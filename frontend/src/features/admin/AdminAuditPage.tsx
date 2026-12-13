import { RefreshCw, Search, ShieldCheck } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { AdminPageHeader, AdminPanel, Badge, PageState, Pagination, useDateFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminAuditPage() {
  const t = useAdminT()
  const date = useDateFormat()
  const [action, setAction] = useState('')
  const [targetType, setTargetType] = useState('')
  const [applied, setApplied] = useState({ action: '', targetType: '' })
  const [offset, setOffset] = useState(0)
  const limit = 25
  useEffect(() => {
    const timeout = window.setTimeout(() => { setApplied({ action: action.trim(), targetType: targetType.trim() }); setOffset(0) }, 350)
    return () => window.clearTimeout(timeout)
  }, [action, targetType])
  const audit = useQuery({
    queryKey: ['admin', 'audit', applied, offset],
    queryFn: () => adminApi.audit({ action: applied.action, targetType: applied.targetType, offset, limit }),
  })
  return <>
    <AdminPageHeader title={t('Audit log')} description={t('Immutable record of administrative actions. Entries persist even if the acting account is later suspended or deleted.')} />
    <AdminPanel>
      <div className="admin-toolbar">
        <label className="admin-search"><Search size={16} aria-hidden="true" /><input value={action} onChange={(event) => setAction(event.target.value)} placeholder={t('Filter by action')} aria-label={t('Filter by action')} /></label>
        <label className="admin-search"><Search size={16} aria-hidden="true" /><input value={targetType} onChange={(event) => setTargetType(event.target.value)} placeholder={t('Filter by target type')} aria-label={t('Filter by target type')} /></label>
        <Button size="small" onClick={() => void audit.refetch()} disabled={audit.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>
      </div>
      <PageState loading={audit.isLoading} error={audit.error} onRetry={() => void audit.refetch()}>
        {audit.data && <div className="admin-table-wrap">
          <table className="admin-table">
            <thead><tr><th>{t('Action')}</th><th>{t('Actor')}</th><th>{t('Target')}</th><th>{t('IP address')}</th><th>{t('Details')}</th><th>{t('Created')}</th></tr></thead>
            <tbody>{audit.data.items.map((entry) => <tr key={entry.id}>
              <td><div className="admin-action-cell"><ShieldCheck size={15} /><code>{entry.action}</code></div></td>
              <td><span className="admin-audit-actor">{entry.actorEmail || '—'}</span>{entry.actorId && <span className="admin-table-note">{entry.actorId}</span>}</td>
              <td><Badge tone="blue">{entry.targetType}</Badge>{entry.targetId && <code className="admin-target-id">{entry.targetId}</code>}</td>
              <td className="admin-nowrap">{entry.ipAddress ?? '—'}</td>
              <td>{entry.details ? <details className="admin-details"><summary>{t('Details')}</summary><pre>{formatDetails(entry.details)}</pre></details> : '—'}</td>
              <td className="admin-nowrap">{date(entry.at)}</td>
            </tr>)}</tbody>
          </table>
          {audit.data.items.length === 0 && <div className="admin-empty-cell">{t('No records match these filters.')}</div>}
          <Pagination offset={offset} limit={limit} total={audit.data.total} onChange={setOffset} />
        </div>}
      </PageState>
    </AdminPanel>
  </>
}

function formatDetails(raw: string) {
  try { return JSON.stringify(JSON.parse(raw), null, 2) } catch { return raw }
}
