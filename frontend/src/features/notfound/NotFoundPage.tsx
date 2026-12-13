import { Home } from 'lucide-react'
import { useLayoutEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import Mascot from '../../components/Mascot'
import { Button } from '../../components/ui'
import './notfound.css'

// Fixed positions keep the composition identical on every visit (and avoid
// random layout work on each render).
const particles = [
  { left: 8, top: 18, size: 3, delay: 0, duration: 11 },
  { left: 18, top: 72, size: 2, delay: -3, duration: 9 },
  { left: 27, top: 34, size: 4, delay: -6, duration: 13 },
  { left: 37, top: 86, size: 2, delay: -1, duration: 10 },
  { left: 46, top: 14, size: 2, delay: -8, duration: 12 },
  { left: 55, top: 78, size: 3, delay: -4, duration: 9 },
  { left: 64, top: 27, size: 2, delay: -10, duration: 14 },
  { left: 73, top: 68, size: 4, delay: -2, duration: 11 },
  { left: 81, top: 22, size: 2, delay: -7, duration: 10 },
  { left: 89, top: 58, size: 3, delay: -5, duration: 12 },
  { left: 12, top: 48, size: 2, delay: -11, duration: 13 },
  { left: 92, top: 84, size: 2, delay: -9, duration: 9 },
]

export default function NotFoundPage() {
  const { t } = useTranslation()
  useLayoutEffect(() => {
    document.documentElement.classList.add('notfound-active')
    return () => document.documentElement.classList.remove('notfound-active')
  }, [])

  return <main className="notfound-page">
    <div className="notfound-glow notfound-glow-primary" aria-hidden="true" />
    <div className="notfound-glow notfound-glow-violet" aria-hidden="true" />
    <div className="notfound-glow notfound-glow-deep" aria-hidden="true" />
    <div className="notfound-particles" aria-hidden="true">
      {particles.map((particle, index) => <span key={index} style={{
        left: `${particle.left}%`, top: `${particle.top}%`, width: particle.size, height: particle.size,
        animationDelay: `${particle.delay}s`, animationDuration: `${particle.duration}s`,
      }} />)}
    </div>

    <span className="notfound-code" aria-hidden="true">404</span>

    <section className="notfound-content">
      <div className="notfound-robot">
        <div className="notfound-robot-glow" aria-hidden="true" />
        <Mascot state="declining" tracking />
      </div>
      <p className="notfound-eyebrow">{t('NeuroLearn AI')}</p>
      <h1>{t("Oops! This page doesn't exist.")}</h1>
      <p className="notfound-copy">{t('The page you were looking for may have moved, or the address may be incomplete.')}</p>
      <Button asChild variant="primary" className="notfound-home">
        <Link to="/"><Home size={18} aria-hidden="true" />{t('Back to Home')}</Link>
      </Button>
    </section>
  </main>
}
