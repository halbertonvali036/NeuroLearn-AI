import { Link } from 'react-router-dom'

export function Brand({ compact = false, to = '/' }: { compact?: boolean; to?: string }) {
  return <Link className="brand" to={to} aria-label="NeuroLearn AI home"><img src="/neurolearn.svg" alt="" width={36} height={36} />{!compact && <span>NeuroLearn <b>AI</b><small>LEARNING WORKSPACE</small></span>}</Link>
}
