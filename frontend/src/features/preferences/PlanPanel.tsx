import { BadgeCheck, Check, CreditCard, Sparkles } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Button, Panel, Pill, Progress, cn } from '../../components/ui'
import { backendMode, http, type PlanOverview } from '../../services/http'

const demoOverview: PlanOverview = {
  currentPlan: 'free', currentPlanName: 'Free', dailyAiUsed: 0, dailyAiLimit: 30,
  paymentsEnabled: false, proAvailable: false,
  notice: 'No payments are processed. Pro is shown as a preview tier and can only be assigned by an administrator; Free is fully usable.',
  tiers: [
    {
      key: 'free', name: 'Free', priceLabel: '$0', billingNote: 'Free forever', dailyAiRequests: 30,
      features: [
        'Adaptive assessments and knowledge map',
        'AI tutor, quiz and flashcard generation with a daily request cap',
        'Document uploads with text extraction and search',
        'Study planner, focus sessions and progress analytics',
        'Accessibility preferences and English, Spanish and Turkish',
      ],
      current: true, purchaseAvailable: true, availabilityNote: null,
    },
    {
      key: 'pro', name: 'Pro', priceLabel: '$4.99', billingNote: 'per month (illustrative)', dailyAiRequests: 200,
      features: [
        'Everything in Free',
        'Higher daily AI request cap for intensive study',
        'Priority AI provider capacity as it becomes available',
        'Advanced study insights and expanded exports (planned)',
        'No payment is collected — Pro is a preview tier',
      ],
      current: false, purchaseAvailable: false,
      availabilityNote: 'Payments are not enabled yet. No upgrade can be purchased.',
    },
  ],
}

export function PlanPanel() {
  const { t } = useTranslation()
  const plan = useQuery({ queryKey: ['account-plan'], queryFn: http.accountPlan, enabled: backendMode, staleTime: 30_000 })
  const overview = plan.data ?? (backendMode ? undefined : demoOverview)
  return <Panel title={t('Plan and usage')} subtitle={t('Plan limits are enforced by the server on AI requests.')}>
    {backendMode && plan.isLoading && <p className="muted">{t('Loading your plan…')}</p>}
    {backendMode && plan.isError && <div className="actions"><p className="muted">{t('Your plan could not be loaded.')}</p><Button size="small" onClick={() => void plan.refetch()}>{t('Retry')}</Button></div>}
    {overview && <div className="plan-stack">
      <div className="plan-summary">
        <div>
          <strong className="plan-current"><BadgeCheck size={17} /> {t('Current plan')}: {t(overview.currentPlanName)}</strong>
          <p className="muted">{t('Daily AI requests used today')}: {overview.dailyAiUsed} / {overview.dailyAiLimit > 0 ? overview.dailyAiLimit : t('No daily cap')}</p>
        </div>
        <Pill tone={overview.currentPlan === 'pro' ? 'violet' : 'green'}>{t(overview.currentPlan === 'pro' ? 'Pro preview' : 'Free plan')}</Pill>
      </div>
      {overview.dailyAiLimit > 0 && <Progress value={Math.min(100, Math.round((overview.dailyAiUsed / overview.dailyAiLimit) * 100))} label={t('Daily AI usage')} />}
      <p className="muted plan-notice"><CreditCard size={15} /> {t(overview.notice)}</p>
      <div className="plan-grid">
        {overview.tiers.map((tier) => <article key={tier.key} className={cn('plan-card', tier.current && 'current')}>
          <div className="plan-card-head">
            <div>
              <h3>{tier.key === 'pro' && <Sparkles size={16} />} {t(tier.name)}</h3>
              <p className="plan-price"><strong>{tier.priceLabel}</strong> <span>{t(tier.billingNote)}</span></p>
            </div>
            {tier.current ? <Pill tone="green">{t('Current plan')}</Pill> : !tier.purchaseAvailable && <Pill>{t('Coming soon')}</Pill>}
          </div>
          <p className="muted plan-limit">{tier.dailyAiRequests > 0
            ? t('Up to {{count}} AI requests per day', { count: tier.dailyAiRequests })
            : t('No plan-specific daily AI cap')}</p>
          <ul className="plan-features">{tier.features.map((feature) => <li key={feature}><Check size={14} />{t(feature)}</li>)}</ul>
          {!tier.purchaseAvailable && <p className="plan-note">{t(tier.availabilityNote ?? 'Payments are not enabled yet.')}</p>}
        </article>)}
      </div>
      <p className="muted plan-footnote">{t('Payments are not enabled. Pro is a preview tier that an administrator can assign; no card is requested and nothing is charged.')}</p>
    </div>}
  </Panel>
}
