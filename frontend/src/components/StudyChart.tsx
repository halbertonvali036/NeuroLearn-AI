import { useId } from 'react'
import { useTranslation } from 'react-i18next'
import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'

export function StudyChart({ series, animate }: { series: { date: string; minutes: number }[]; animate: boolean }) {
  const { t, i18n } = useTranslation()
  const id = useId()
  const short = new Intl.DateTimeFormat(i18n.language, { weekday: 'short' })
  const full = new Intl.DateTimeFormat(i18n.language, { month: 'long', day: 'numeric' })
  return <div className="chart" role="group" aria-label={t('Study minutes')}>
    <ResponsiveContainer width="100%" height="100%" minWidth={0}><AreaChart data={series} margin={{ top: 12, right: 12, left: -24, bottom: 0 }} accessibilityLayer>
      <defs><linearGradient id={id} x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="var(--chart)" stopOpacity={0.32}/><stop offset="100%" stopColor="var(--chart)" stopOpacity={0.015}/></linearGradient></defs>
      <CartesianGrid vertical={false} stroke="var(--border)" strokeDasharray="4 5"/>
      <XAxis dataKey="date" axisLine={false} tickLine={false} tickMargin={10} minTickGap={12} tick={{ fill: 'var(--muted)', fontSize: 12 }}
        tickFormatter={(date: string) => short.format(new Date(`${date}T12:00:00`))}/>
      <YAxis allowDecimals={false} axisLine={false} tickLine={false} tick={{ fill: 'var(--muted)', fontSize: 11 }}/>
      <Tooltip labelFormatter={(value) => full.format(new Date(`${value}T12:00:00`))} contentStyle={{ background: 'var(--surface)', borderColor: 'var(--border)', color: 'var(--text)', borderRadius: 12 }} itemStyle={{ color: 'var(--text)' }}/>
      <Area name={t('Study minutes')} type="monotone" dataKey="minutes" stroke="var(--chart)" strokeWidth={2.5} fill={`url(#${id})`} isAnimationActive={animate}/>
    </AreaChart></ResponsiveContainer>
  </div>
}
