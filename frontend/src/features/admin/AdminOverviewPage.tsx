import { Activity, Bot, BookOpenCheck, Clock3, FileWarning, Megaphone, MessageSquare, RefreshCw, ShieldCheck, UserCheck, Users } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Button, Progress } from '../../components/ui'
import { adminApi } from './api'
import { AdminPageHeader, AdminPanel, PageState, StatCard, useDateFormat, useNumberFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminOverviewPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const overview = useQuery({ queryKey: ['admin', 'overview'], queryFn: adminApi.overview, refetchInterval: 60_000 })

  return <>
    <AdminPageHeader title={t('Overview')} description={t('What changed in the last seven days.')}
      actions={<Button size="small" onClick={() => void overview.refetch()} disabled={overview.isFetching}>
        <RefreshCw size={15} className={overview.isFetching ? 'admin-spin' : undefined} />{t('Refresh')}
      </Button>} />
    <PageState loading={overview.isLoading} error={overview.error} onRetry={() => void overview.refetch()}>
      {overview.data && <div className="admin-stack">
        <div className="admin-stat-grid">
          <StatCard label={t('Total users')} value={number(overview.data.totalUsers)} hint={`${number(overview.data.newUsers7d)} ${t('New users (7d)').toLowerCase()}`} icon={Users} tone="violet" />
          <StatCard label={t('Active users (30d)')} value={number(overview.data.activeUsers30d)} hint={`${number(overview.data.activeSessions)} ${t('Active sessions').toLowerCase()}`} icon={UserCheck} tone="blue" />
          <StatCard label={t('AI requests (24h)')} value={number(overview.data.aiRequests24h)} hint={`${number(overview.data.aiFailures24h)} ${t('Failed').toLowerCase()}`} icon={Bot} tone={overview.data.aiFailures24h > 0 ? 'amber' : 'green'} />
          <StatCard label={t('Documents')} value={number(overview.data.totalDocuments)} hint={`${number(overview.data.processingDocuments)} ${t('Processing').toLowerCase()} · ${number(overview.data.failedDocuments)} ${t('Failed').toLowerCase()}`} icon={BookOpenCheck} tone={overview.data.failedDocuments > 0 ? 'rose' : 'green'} />
          <StatCard label={t('Assessments taken')} value={number(overview.data.assessmentsTaken)} hint={`${number(overview.data.totalConcepts)} ${t('Concepts').toLowerCase()}`} icon={Activity} tone="blue" />
          <StatCard label={t('Average mastery')} value={overview.data.averageMastery == null ? '—' : `${overview.data.averageMastery.toFixed(1)}%`} icon={ShieldCheck} tone="violet" />
        </div>

        <div className="admin-grid-2">
          <AdminPanel title={t('Platform operations')} subtitle={t('Accounts by role and current access state.')}>
            <div className="admin-breakdown">
              {[
                ['Students', overview.data.students, 'violet'],
                ['Teachers', overview.data.teachers, 'blue'],
                ['Administrators', overview.data.administrators, 'amber'],
                ['SuperAdmin', overview.data.superAdmins, 'rose'],
                ['Suspended', overview.data.suspendedUsers, 'red'],
              ].map(([label, value, tone]) => <div className="admin-breakdown-row" key={String(label)}>
                <div><span>{t(String(label))}</span><strong>{number(Number(value))}</strong></div>
                <Progress value={overview.data!.totalUsers ? Math.round((Number(value) / overview.data!.totalUsers) * 100) : 0} label={t(String(label))} tone={String(tone)} />
              </div>)}
            </div>
          </AdminPanel>

          <AdminPanel title={t('Needs attention')} subtitle={t('Open work queued for the administration team.')}>
            <div className="admin-attention">
              <Link to="/admin/feedback"><MessageSquare size={18} /><div><strong>{number(overview.data.openFeedback)}</strong><span>{t('Open feedback')}</span></div></Link>
              <Link to="/admin/documents"><FileWarning size={18} /><div><strong>{number(overview.data.failedDocuments)}</strong><span>{t('Failed')}</span></div></Link>
              <Link to="/admin/announcements"><Megaphone size={18} /><div><strong>{number(overview.data.publishedAnnouncements)}</strong><span>{t('Published announcements')}</span></div></Link>
              <Link to="/admin/ai"><Bot size={18} /><div><strong>{number(overview.data.aiRequests7d)}</strong><span>{t('AI requests (7d)')}</span></div></Link>
            </div>
          </AdminPanel>
        </div>

        <div className="admin-grid-3">
          <AdminPanel title={t('Learning footprint')}>
            <dl className="admin-metrics">
              <div><dt>{t('Subjects')}</dt><dd>{number(overview.data.totalSubjects)}</dd></div>
              <div><dt>{t('Concepts')}</dt><dd>{number(overview.data.totalConcepts)}</dd></div>
              <div><dt>{t('Assessments taken')}</dt><dd>{number(overview.data.assessmentsTaken)}</dd></div>
              <div><dt>{t('AI tokens (7d)')}</dt><dd>{number(overview.data.aiTokens7d)}</dd></div>
            </dl>
          </AdminPanel>
          <AdminPanel title={t('Document pipeline')}>
            <dl className="admin-metrics">
              <div><dt>{t('Processing')}</dt><dd>{number(overview.data.processingDocuments)}</dd></div>
              <div><dt>{t('Failed')}</dt><dd>{number(overview.data.failedDocuments)}</dd></div>
              <div><dt>{t('Documents')}</dt><dd>{number(overview.data.totalDocuments)}</dd></div>
              <div><dt>{t('AI requests (24h)')}</dt><dd>{number(overview.data.aiRequests24h)}</dd></div>
            </dl>
          </AdminPanel>
          <AdminPanel title={t('Generated')}>
            <div className="admin-generated"><Clock3 size={18} /><div><strong>{date(overview.data.generatedAt)}</strong><span>{t('Refresh')}</span></div></div>
            <p className="admin-muted">{t('All figures are read directly from PostgreSQL and recorded AI usage; no values are estimated.')}</p>
          </AdminPanel>
        </div>
      </div>}
    </PageState>
  </>
}
