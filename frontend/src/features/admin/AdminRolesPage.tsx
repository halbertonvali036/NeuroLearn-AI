import { Check, Minus, RefreshCw, ShieldCheck } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { AdminPageHeader, AdminPanel, Badge, PageState, roleTone, useNumberFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminRolesPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const roles = useQuery({ queryKey: ['admin', 'roles'], queryFn: adminApi.roles })
  return <>
    <AdminPageHeader title={t('Roles & permissions')} description={t('The authoritative backend permission model. Role assignment is enforced at the data-access layer, not only in this interface.')}
      actions={<Button size="small" onClick={() => void roles.refetch()} disabled={roles.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>} />
    <PageState loading={roles.isLoading} error={roles.error} onRetry={() => void roles.refetch()}>
      {roles.data && <div className="admin-stack">
        <div className="admin-role-grid">
          {roles.data.roles.map((role) => <AdminPanel key={role.name} className="admin-role-card">
            <div className="admin-role-head">
              <span className={`admin-role-icon admin-tone-${roleTone(role.name)}`}><ShieldCheck size={20} /></span>
              <div><h2>{t(role.name)}</h2><Badge tone={roleTone(role.name)}>{number(role.userCount)} {t('Members').toLowerCase()}</Badge></div>
            </div>
            <p>{role.description}</p>
            <ul className="admin-permission-list">
              {role.permissions.map((permission) => <li key={permission}><Check size={14} /><code>{permission}</code></li>)}
            </ul>
          </AdminPanel>)}
        </div>

        <AdminPanel title={t('Permission matrix')} subtitle={t('Capabilities are additive up the role hierarchy.')}>
          <div className="admin-table-wrap">
            <table className="admin-table admin-permission-table">
              <thead><tr><th>{t('Role')}</th>{roles.data.roles.map((role) => <th key={role.name}><Badge tone={roleTone(role.name)}>{t(role.name)}</Badge></th>)}</tr></thead>
              <tbody>
                {roles.data.permissions.map((permission) => <tr key={permission.key}>
                  <td><strong>{permission.label}</strong><span className="admin-table-note">{permission.description}</span><code>{permission.key}</code></td>
                  {roles.data!.roles.map((role) => <td key={role.name} className="admin-center">
                    {permission.roles.includes(role.name) ? <Check size={16} className="admin-check" aria-label={t('Yes')} /> : <Minus size={16} className="admin-minus" aria-label={t('No')} />}
                  </td>)}
                </tr>)}
              </tbody>
            </table>
          </div>
        </AdminPanel>
      </div>}
    </PageState>
  </>
}
