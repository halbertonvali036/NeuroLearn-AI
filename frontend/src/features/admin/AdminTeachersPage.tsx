import { GraduationCap, RefreshCw } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Button } from '../../components/ui'
import { adminApi } from './api'
import { AdminEmpty, AdminPageHeader, AdminPanel, Badge, PageState, useDateFormat, useNumberFormat } from './components'
import { useAdminT } from './i18n'

export default function AdminTeachersPage() {
  const t = useAdminT()
  const number = useNumberFormat()
  const date = useDateFormat()
  const teachers = useQuery({ queryKey: ['admin', 'teachers'], queryFn: adminApi.teachers })
  return <>
    <AdminPageHeader title={t('Teachers')} description={t('Classroom and assignment load for every account holding the Teacher role.')}
      actions={<Button size="small" onClick={() => void teachers.refetch()} disabled={teachers.isFetching}><RefreshCw size={15} />{t('Refresh')}</Button>} />
    <AdminPanel>
      <PageState loading={teachers.isLoading} error={teachers.error} onRetry={() => void teachers.refetch()}>
        {teachers.data && (teachers.data.length === 0
          ? <AdminEmpty title={t('No teachers yet')} description={t('Grant the Teacher role from the Users page to see classroom oversight here.')}
            action={<Button asChild><Link to="/admin/users">{t('Users')}</Link></Button>} />
          : <div className="admin-table-wrap">
            <table className="admin-table">
              <thead><tr><th>{t('Display name')}</th><th>{t('Status')}</th><th>{t('Classrooms')}</th><th>{t('Members')}</th><th>{t('Assignments')}</th><th>{t('Created')}</th></tr></thead>
              <tbody>{teachers.data.map((teacher) => <tr key={teacher.id}>
                <td><div className="admin-user-cell"><span className="admin-avatar small" aria-hidden="true"><GraduationCap size={15} /></span><div><strong>{teacher.displayName || '—'}</strong><span>{teacher.email}</span></div></div></td>
                <td><Badge tone={teacher.suspended ? 'red' : 'green'}>{teacher.suspended ? t('Suspended') : t('Active')}</Badge></td>
                <td>{number(teacher.classrooms)}</td>
                <td>{number(teacher.students)}</td>
                <td>{number(teacher.assignments)}</td>
                <td className="admin-nowrap">{date(teacher.createdAt, false)}</td>
              </tr>)}</tbody>
            </table>
          </div>)}
      </PageState>
    </AdminPanel>
  </>
}
