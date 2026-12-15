import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'

export function ConnectionStatus({ label, translate }: { label?: string; translate?: (key: string) => string }) {
  const { t } = useTranslation()
  const [slow, setSlow] = useState(false)
  useEffect(() => {
    const timer = window.setTimeout(() => setSlow(true), 4000)
    return () => window.clearTimeout(timer)
  }, [])

  return <div className="connection-status" role="status">
    {label && <strong>{label}</strong>}
    {slow && <p>{(translate ?? t)('The server is taking longer than usual. It may be starting up after being idle.')}</p>}
  </div>
}
