import { LockKeyhole, RefreshCw, Save, Settings2 } from 'lucide-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { useAdminAuth } from './auth'
import { AdminPageHeader, AdminPanel, Badge, Field, PageState, useDateFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminSettingsPage() {
  const t = useAdminT()
  const date = useDateFormat()
  const isSuper = useAdminAuth((state) => state.account?.roles.includes('SuperAdmin') ?? false)
  const refreshContext = useAdminAuth((state) => state.refreshContext)
  const queryClient = useQueryClient()
  const settings = useQuery({ queryKey: ['admin', 'settings'], queryFn: adminApi.settings })
  const [values, setValues] = useState<Record<string, string>>({})
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  useEffect(() => { if (settings.data) setValues(Object.fromEntries(settings.data.map((item) => [item.key, item.value]))) }, [settings.data])
  const save = useMutation({
    mutationFn: () => adminApi.updateSettings(values),
    onSuccess: async (updated) => {
      setValues(Object.fromEntries(updated.map((item) => [item.key, item.value])))
      await queryClient.invalidateQueries({ queryKey: ['admin', 'settings'] })
      await queryClient.invalidateQueries({ queryKey: ['admin', 'audit'] })
      await refreshContext()
      setError(''); setMessage(t('Platform settings saved.'))
    },
    onError: (failure) => { setMessage(''); setError(failure instanceof Error ? failure.message : t('The request could not be completed.')) },
  })
  return <>
    <AdminPageHeader title={t('Settings')} description={t('Settings are validated server-side. Registration and platform name changes take effect immediately.')}
      actions={<Button size="small" onClick={() => void settings.refetch()} disabled={settings.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>} />
    <PageState loading={settings.isLoading} error={settings.error} onRetry={() => void settings.refetch()}>
      {settings.data && <div className="admin-grid-2 admin-align-start">
        <AdminPanel title={t('Platform settings')} subtitle={isSuper ? t('Settings are validated server-side. Registration and platform name changes take effect immediately.') : t('Only a SuperAdmin can manage administrator accounts or platform settings.')}>
          {!isSuper && <p className="admin-notice"><LockKeyhole size={16} />{t('Read-only')}</p>}
          {message && <p className="admin-notice admin-notice-success" role="status">{message}</p>}
          {error && <p className="admin-notice admin-notice-error" role="alert">{error}</p>}
          <div className="admin-settings">
            {settings.data.map((item) => <div key={item.key} className="admin-setting">
              <div className="admin-setting-head"><div><strong>{t(item.label)}</strong><code>{item.key}</code></div><Badge tone={item.type === 'boolean' ? 'amber' : 'blue'}>{item.type}</Badge></div>
              <p>{t(item.description)}</p>
              {item.type === 'boolean'
                ? <label className="admin-switch"><input type="checkbox" disabled={!isSuper}
                  checked={values[item.key] === 'true'} onChange={(event) => setValues((current) => ({ ...current, [item.key]: event.target.checked ? 'true' : 'false' }))} /><span>{values[item.key] === 'true' ? t('Active') : t('No')}</span></label>
                : <Field label={t(item.label)}><input type={item.type === 'number' ? 'number' : item.type === 'email' ? 'email' : 'text'} min={0} max={10000} value={values[item.key] ?? ''} disabled={!isSuper || !item.editable}
                  onChange={(event) => setValues((current) => ({ ...current, [item.key]: event.target.value }))} /></Field>}
              {item.updatedAt && <small className="admin-setting-meta">{date(item.updatedAt)}{item.updatedByEmail ? ` · ${item.updatedByEmail}` : ''}</small>}
            </div>)}
          </div>
          {isSuper && <div className="admin-dialog-actions"><Button variant="primary" onClick={() => save.mutate()} disabled={save.isPending}><Save size={15} />{t('Save settings')}</Button></div>}
        </AdminPanel>
        <AdminPanel title={t('Platform')}>
          <div className="admin-generated"><Settings2 size={18} /><div><strong>{values['Platform.Name'] || 'NeuroLearn AI'}</strong><span>{t('Administration')}</span></div></div>
          <dl className="admin-metrics">
            <div><dt>{t('Language')}</dt><dd>EN · ES · TR</dd></div>
            <div><dt>{t('Theme')}</dt><dd>{t('Light')} / {t('Dark')}</dd></div>
            <div><dt>{t('Registration.Enabled')}</dt><dd>{values['Registration.Enabled'] === 'true' ? t('Yes') : t('No')}</dd></div>
          </dl>
          <p className="admin-muted">{t('All figures are read directly from PostgreSQL and recorded AI usage; no values are estimated.')}</p>
        </AdminPanel>
      </div>}
    </PageState>
  </>
}
