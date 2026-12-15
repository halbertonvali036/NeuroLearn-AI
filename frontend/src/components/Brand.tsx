import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'

export function Brand({ compact = false, to = '/' }: { compact?: boolean; to?: string }) {
  const { t } = useTranslation()
  return <Link className="brand" to={to} aria-label={t('NeuroLearn AI home')}><img src="/neurolearn.svg" alt="" width={36} height={36} />{!compact && <span>NeuroLearn <b>AI</b><small>{t('LEARNING WORKSPACE')}</small></span>}</Link>
}
