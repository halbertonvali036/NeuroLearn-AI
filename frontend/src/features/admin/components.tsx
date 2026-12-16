import { ChevronLeft, ChevronRight, type LucideIcon } from 'lucide-react'
import { useEffect, useState, type ReactNode } from 'react'
import { Button, Empty, ErrorState, Skeleton, cn } from '../../components/ui'
import { useAdminPreferences } from './preferences'
import { useAdminT } from './i18n'

export function AdminPageHeader({ title, description, actions }: { title: string; description: string; actions?: ReactNode }) {
  return <header className="admin-page-header">
    <div><h1>{title}</h1><p>{description}</p></div>
    {actions && <div className="admin-page-actions">{actions}</div>}
  </header>
}

export function StatCard({ label, value, hint, tone = 'violet', icon: Icon }: {
  label: string; value: ReactNode; hint?: string; tone?: string; icon?: LucideIcon
}) {
  return <div className={cn('admin-stat', `admin-tone-${tone}`)}>
    <div className="admin-stat-top"><span>{label}</span>{Icon && <span className="admin-stat-icon"><Icon size={17} aria-hidden="true" /></span>}</div>
    <strong>{value}</strong>
    {hint && <small>{hint}</small>}
  </div>
}

export function AdminPanel({ title, subtitle, action, children, className }: {
  title?: string; subtitle?: string; action?: ReactNode; children: ReactNode; className?: string
}) {
  return <section className={cn('admin-panel', className)}>
    {(title || action) && <div className="admin-panel-head"><div>{title && <h2>{title}</h2>}{subtitle && <p>{subtitle}</p>}</div>{action}</div>}
    {children}
  </section>
}

export function Badge({ tone = 'neutral', children }: { tone?: string; children: ReactNode }) {
  return <span className={cn('admin-badge', `admin-badge-${tone}`)}>{children}</span>
}

export function PageState({ loading, error, onRetry, children }: {
  loading: boolean; error?: unknown; onRetry?: () => void; children: ReactNode
}) {
  const t = useAdminT()
  if (loading) return <div className="admin-state"><Skeleton label={t('Loading administration data')} /></div>
  if (error) return <div className="admin-state"><ErrorState message={error instanceof Error ? error.message : t('The request could not be completed.')} retry={onRetry} /></div>
  return <>{children}</>
}

export function AdminEmpty({ title, description, action }: { title: string; description?: string; action?: ReactNode }) {
  return <Empty title={title} description={description} action={action} />
}

export function Pagination({ offset, limit, total, onChange }: {
  offset: number; limit: number; total: number; onChange: (offset: number) => void
}) {
  const t = useAdminT()
  if (total === 0) return null
  const page = Math.floor(offset / limit) + 1
  const pages = Math.max(1, Math.ceil(total / limit))
  return <div className="admin-pagination">
    <span>{t('Page')} {page} / {pages} · {total.toLocaleString()}</span>
    <div>
      <Button size="small" onClick={() => onChange(Math.max(0, offset - limit))} disabled={offset <= 0}><ChevronLeft size={15} />{t('Previous')}</Button>
      <Button size="small" onClick={() => onChange(offset + limit)} disabled={offset + limit >= total}>{t('Next')}<ChevronRight size={15} /></Button>
    </div>
  </div>
}

/**
 * Recharts animates in JavaScript, so the global reduced-motion CSS rule cannot
 * stop it. Charts call this hook and disable their animation when the visitor
 * asks for reduced motion at the operating-system level.
 */
export function usePrefersReducedMotion() {
  const [reduced, setReduced] = useState(() =>
    typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches)
  useEffect(() => {
    const query = window.matchMedia('(prefers-reduced-motion: reduce)')
    const sync = () => setReduced(query.matches)
    query.addEventListener('change', sync)
    return () => query.removeEventListener('change', sync)
  }, [])
  return reduced
}

export function useNumberFormat() {
  const language = useAdminPreferences((state) => state.language)
  return (value: number | null | undefined, fallback = '—') => value == null ? fallback : new Intl.NumberFormat(language).format(value)
}

export function useDateFormat() {
  const language = useAdminPreferences((state) => state.language)
  const locale = language === 'es' ? 'es-ES' : language === 'tr' ? 'tr-TR' : 'en-GB'
  return (value: string | null | undefined, withTime = true) => {
    if (!value) return '—'
    const date = new Date(value)
    if (Number.isNaN(date.getTime())) return '—'
    return new Intl.DateTimeFormat(locale, withTime
      ? { dateStyle: 'medium', timeStyle: 'short' }
      : { dateStyle: 'medium' }).format(date)
  }
}

export function useDurationFormat() {
  const language = useAdminPreferences((state) => state.language)
  return (seconds: number) => {
    const s = Math.max(0, Math.floor(seconds))
    const d = Math.floor(s / 86400)
    const h = Math.floor((s % 86400) / 3600)
    const m = Math.floor((s % 3600) / 60)
    const format = (value: number, unit: 'day' | 'hour' | 'minute') =>
      new Intl.NumberFormat(language, { style: 'unit', unit, unitDisplay: 'short' }).format(value)
    if (d > 0) return `${format(d, 'day')} ${format(h, 'hour')}`
    if (h > 0) return `${format(h, 'hour')} ${format(m, 'minute')}`
    return format(m, 'minute')
  }
}

export function roleTone(role: string): string {
  if (role === 'SuperAdmin') return 'rose'
  if (role === 'Administrator') return 'violet'
  if (role === 'Teacher') return 'blue'
  return 'neutral'
}

export function statusTone(status: string): string {
  if (['ok', 'healthy', 'completed', 'published', 'resolved', 'succeeded'].includes(status)) return 'green'
  if (['warning', 'degraded', 'pending', 'processing', 'reviewed', 'open', 'draft'].includes(status)) return 'amber'
  if (['error', 'unhealthy', 'failed', 'suspended', 'dismissed'].includes(status)) return 'red'
  if (['archived'].includes(status)) return 'neutral'
  return 'blue'
}

export function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return <label className="admin-field"><span>{label}</span>{children}{hint && <small>{hint}</small>}</label>
}
