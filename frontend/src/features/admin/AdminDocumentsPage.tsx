import { BookOpenCheck, Boxes, FileText, Layers, RefreshCw, TriangleAlert } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { AdminEmpty, AdminPageHeader, AdminPanel, Badge, PageState, StatCard, statusTone, useDateFormat, useNumberFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminDocumentsPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const documents = useQuery({ queryKey: ['admin', 'documents'], queryFn: adminApi.documents })
  return <>
    <AdminPageHeader title={t('Documents & learning')} description={t('Aggregate document pipeline and learning content health. Document bodies stay private; only operational metadata is shown.')}
      actions={<Button size="small" onClick={() => void documents.refetch()} disabled={documents.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>} />
    <PageState loading={documents.isLoading} error={documents.error} onRetry={() => void documents.refetch()}>
      {documents.data && <div className="admin-stack">
        <div className="admin-stat-grid admin-stat-grid-4">
          <StatCard label={t('Documents')} value={number(documents.data.total)} hint={`${number(documents.data.completed)} ${t('Completed').toLowerCase()}`} icon={FileText} tone="violet" />
          <StatCard label={t('Processing')} value={number(documents.data.processing + documents.data.pending)} hint={`${number(documents.data.uploaded)} ${t('Uploaded').toLowerCase()}`} icon={BookOpenCheck} tone="amber" />
          <StatCard label={t('Failed')} value={number(documents.data.failed)} icon={TriangleAlert} tone={documents.data.failed > 0 ? 'rose' : 'green'} />
          <StatCard label={t('Embedded chunks')} value={number(documents.data.embeddedChunks)} hint={`${number(documents.data.chunks)} ${t('Pending').toLowerCase()}`} icon={Layers} tone="blue" />
        </div>
        <div className="admin-grid-3">
          <AdminPanel title={t('Document health')}>
            <dl className="admin-metrics">
              <div><dt>{t('Completed')}</dt><dd>{number(documents.data.completed)}</dd></div>
              <div><dt>{t('Processing')}</dt><dd>{number(documents.data.processing)}</dd></div>
              <div><dt>{t('Pending')}</dt><dd>{number(documents.data.pending)}</dd></div>
              <div><dt>{t('Failed')}</dt><dd>{number(documents.data.failed)}</dd></div>
              <div><dt>{t('Intelligence analysis')}</dt><dd>{number(documents.data.intelligencePending)} / {number(documents.data.intelligenceFailed)}</dd></div>
            </dl>
          </AdminPanel>
          <AdminPanel title={t('Text pipeline')}>
            <dl className="admin-metrics">
              <div><dt>{t('Sections')}</dt><dd>{number(documents.data.sections)}</dd></div>
              <div><dt>{t('Chunks')}</dt><dd>{number(documents.data.chunks)}</dd></div>
              <div><dt>{t('Embedded chunks')}</dt><dd>{number(documents.data.embeddedChunks)}</dd></div>
            </dl>
          </AdminPanel>
          <AdminPanel title={t('Learning footprint')}>
            <dl className="admin-metrics">
              <div><dt>{t('Subjects')}</dt><dd>{number(documents.data.subjects)}</dd></div>
              <div><dt>{t('Concepts')}</dt><dd>{number(documents.data.concepts)}</dd></div>
              <div><dt>{t('Decks')}</dt><dd>{number(documents.data.decks)}</dd></div>
              <div><dt>{t('Cards')}</dt><dd>{number(documents.data.cards)}</dd></div>
              <div><dt>{t('Assessments taken')}</dt><dd>{number(documents.data.assessmentsTaken)}</dd></div>
            </dl>
          </AdminPanel>
        </div>
        <AdminPanel title={t('Recent processing failures')} subtitle={`${documents.data.failed} ${t('Failed').toLowerCase()}`}>
          {documents.data.recentFailures.length === 0 ? <AdminEmpty title={t('No recent document failures.')} />
            : <div className="admin-table-wrap"><table className="admin-table">
              <thead><tr><th>{t('Documents')}</th><th>{t('Owner')}</th><th>{t('Error')}</th><th>{t('Status')}</th><th>{t('Created')}</th></tr></thead>
              <tbody>{documents.data.recentFailures.map((failure) => <tr key={failure.id}>
                <td><Boxes size={15} className="admin-inline-icon" />{failure.name}</td>
                <td>{failure.ownerEmail || '—'}</td>
                <td><code>{failure.errorCode ?? '—'}</code></td>
                <td><Badge tone={statusTone('failed')}>{t('Failed')}</Badge></td>
                <td className="admin-nowrap">{date(failure.updatedAt)}</td>
              </tr>)}</tbody>
            </table></div>}
        </AdminPanel>
      </div>}
    </PageState>
  </>
}
