import { BookOpen, Code2, FlaskConical, Sigma } from 'lucide-react'

const icons = { violet: Code2, blue: Sigma, rose: BookOpen, amber: FlaskConical }

export function SubjectGlyph({ tone }: { tone: string }) {
  const Icon = icons[tone as keyof typeof icons] ?? BookOpen
  return <span className={`icon-box tone-${tone}`} aria-hidden="true"><Icon size={18}/></span>
}
