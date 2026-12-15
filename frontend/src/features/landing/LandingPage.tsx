import {
  Accessibility, ArrowDown, ArrowRight, BookOpen, CalendarDays, Check, ClipboardList, Code2, FileText,
  Languages, Layers, MessageSquare, Network, ScanText, Shield, Sparkles, Target, Timer,
} from 'lucide-react'
import { useEffect, useRef, useState, type HTMLAttributes, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { ThemeToggle } from '../../components/ThemeToggle'
import { languages, usePreferences, usePublicAppearance } from '../../app/preferences'
import { useWorkspace } from '../../app/store'
import { Brand } from '../../components/Brand'
import { MascotStage } from '../../components/MascotStage'
import { Button, Pill, Progress } from '../../components/ui'
import type { Language } from '../../domain/models'
import { learningMetrics } from '../../domain/metrics'
import { createFixture } from '../../data/fixtures'
import { backendMode } from '../../services/http'
import './landing.css'

const previewTabs = [
  { name: 'Knowledge Map', icon: Network },
  { name: 'Adaptive Exams', icon: ClipboardList },
  { name: 'Study Planner', icon: CalendarDays },
] as const
const stages = [
  { name: 'Study material', detail: 'Start with class notes, a subject, or an uploaded document.', icon: FileText },
  { name: 'Concept extraction', detail: 'See the ideas and prerequisites behind a topic.', icon: Layers },
  { name: 'Diagnostic', detail: 'Answer short questions that adapt to your responses.', icon: ClipboardList },
  { name: 'Knowledge Map', detail: 'See which concepts are solid and where to focus.', icon: Network },
  { name: 'Personalized plan', detail: 'Make room for practice around classes and deadlines.', icon: CalendarDays },
  { name: 'Practice', detail: 'Use focused questions, tutor hints and flashcards.', icon: Target },
  { name: 'Reassessment', detail: 'Check what has changed and adjust your next step.', icon: Check },
]
const heroIndicators = [
  { label: 'AI Tutor', icon: MessageSquare },
  { label: 'Smart Documents', icon: ScanText },
  { label: 'Knowledge Map', icon: Network },
  { label: 'Adaptive Exams', icon: ClipboardList },
]
const capabilityStrip = ['AI Tutor', 'Smart Documents', 'Adaptive Exams', 'Knowledge Map', 'Study Planner', 'Flashcards', 'Focus Zone', 'EN · AZ · TR']
const coreFeatures = [
  { name: 'AI Tutor', detail: 'Concept- and document-grounded hints, with citations you can check.', icon: MessageSquare, to: '/app/tutor', tone: 'violet' },
  { name: 'Smart Documents', detail: 'Upload notes or scanned pages; extract concepts and searchable text.', icon: ScanText, to: '/app/documents', tone: 'blue' },
  { name: 'Knowledge Map', detail: 'See prerequisites and mastery for every concept you study.', icon: Network, to: '/app/map', tone: 'violet' },
  { name: 'Adaptive Exams', detail: 'Diagnostics and practice that adjust difficulty to your answers.', icon: ClipboardList, to: '/app/exams', tone: 'mastered' },
  { name: 'Study Planner', detail: 'Schedule focused practice around your classes and deadlines.', icon: CalendarDays, to: '/app/planner', tone: 'amber' },
  { name: 'Flashcards', detail: 'Spaced-repetition review generated from your own material.', icon: Layers, to: '/app/flashcards', tone: 'rose' },
]
const studyTrio = [
  { name: 'Study Planner', detail: 'Turns weak concepts and deadlines into a weekly schedule.', icon: CalendarDays, to: '/app/planner' },
  { name: 'Flashcards', detail: 'Spaced repetition, generated from your subjects or documents.', icon: Layers, to: '/app/flashcards' },
  { name: 'Focus Zone', detail: 'A simple timer that logs study sessions to your analytics.', icon: Timer, to: '/app/focus' },
]
const faqItems = [
  { q: 'Is this just a chatbot wrapped around a login page?', a: 'No. The core loop is deterministic: assessment scoring, mastery and study schedules are computed by the app itself. AI explains, suggests and generates draft content that flows through the same validated save paths as anything you create by hand.' },
  { q: 'Do I need an account to try it?', a: backendMode ? 'Yes, in real mode a private workspace account keeps your progress, documents and conversations yours.' : 'No. This build runs an interactive demo with fictional sample data and no account required - look for the sign-in option to switch to a private workspace.' },
  { q: 'What happens if an AI provider isn’t configured?', a: 'AI-dependent features (the Tutor, quiz/flashcard generation) say so explicitly and fail clearly - the app never substitutes a canned or fabricated reply.' },
  { q: 'Can the AI tutor cite things that weren’t actually in my material?', a: 'No. Citations are checked against the sources actually retrieved for that reply before being shown - an unverifiable citation is dropped rather than displayed.' },
  { q: 'What languages are supported?', a: 'English, Azerbaijani and Turkish across the core interface - navigation, dashboards, settings and account screens - with accessibility preferences that apply everywhere.' },
]

function useReveal<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const [shown, setShown] = useState(false)
  useEffect(() => {
    const node = ref.current
    if (!node || typeof IntersectionObserver === 'undefined' || window.matchMedia('(prefers-reduced-motion: reduce)').matches) { setShown(true); return }
    const observer = new IntersectionObserver(([entry]) => { if (entry.isIntersecting) { setShown(true); observer.disconnect() } }, { rootMargin: '0px 0px -8% 0px', threshold: .12 })
    observer.observe(node)
    return () => observer.disconnect()
  }, [])
  return { ref, className: shown ? 'reveal reveal-shown' : 'reveal' }
}

function Reveal({ children, className = '', as = 'div', ...rest }: { children: ReactNode; className?: string; as?: 'div' | 'section' } & HTMLAttributes<HTMLElement>) {
  const reveal = useReveal<HTMLElement>()
  const Tag = as
  return <Tag ref={reveal.ref as never} className={`${reveal.className} ${className}`} {...rest}>{children}</Tag>
}

const mapNodes = [
  { id: 'conditionals', name: 'Conditionals', x: 10, y: 70 },
  { id: 'loops', name: 'Loops', x: 32, y: 20 },
  { id: 'functions', name: 'Functions', x: 58, y: 55 },
  { id: 'recursion', name: 'Recursion', x: 82, y: 15 },
  { id: 'arrays', name: 'Arrays', x: 55, y: 95 },
  { id: 'algorithms', name: 'Algorithms', x: 88, y: 72 },
] as const
const mapEdges: [string, string][] = [['conditionals', 'loops'], ['loops', 'functions'], ['functions', 'recursion'], ['loops', 'arrays'], ['arrays', 'algorithms']]

function KnowledgeMapPreview() {
  const { t } = useTranslation()
  const [active, setActive] = useState<string>()
  const connected = new Set(mapEdges.filter(([a, b]) => a === active || b === active).flat())
  const point = (id: string) => mapNodes.find((node) => node.id === id)!
  return <div className="np-map-canvas" role="group" aria-label={t('Example concept map: conditionals leading to loops, functions, recursion, arrays and algorithms')}>
    <svg viewBox="0 0 100 100" preserveAspectRatio="none" className="np-map-edges" aria-hidden="true">
      {mapEdges.map(([a, b]) => {
        const pa = point(a), pb = point(b)
        const on = active ? connected.has(a) && connected.has(b) : false
        return <line key={`${a}-${b}`} x1={pa.x} y1={pa.y} x2={pb.x} y2={pb.y} className={on ? 'np-map-edge np-map-edge-active' : 'np-map-edge'} />
      })}
    </svg>
    {mapNodes.map((node) => <button type="button" key={node.id} className={active === node.id || connected.has(node.id) ? 'np-map-node np-map-node-active' : 'np-map-node'}
      style={{ left: `${node.x}%`, top: `${node.y}%` }} onMouseEnter={() => setActive(node.id)} onFocus={() => setActive(node.id)}
      onMouseLeave={() => setActive(undefined)} onBlur={() => setActive(undefined)}>{t(node.name)}</button>)}
  </div>
}

function Preview() {
  const { t } = useTranslation()
  const current = useWorkspace()
  const [sample] = useState(() => backendMode ? createFixture() : undefined)
  const workspace = sample ?? current
  const metrics = learningMetrics(workspace)
  const [tab, setTab] = useState<(typeof previewTabs)[number]['name']>('Knowledge Map')
  const [active, setActive] = useState('loops')
  const cs = workspace.concepts.filter((concept) => concept.subjectId === 'cs')
  const node = cs.find((concept) => concept.id === active) ?? cs[0]
  return <div className="preview-frame" id="product-preview">
    <div className="preview-top"><span><i /><i /><i /></span><span>{t('NeuroLearn / Student workspace')}</span><Pill tone="violet">{backendMode ? t('FICTIONAL PREVIEW') : t('LIVE DEMO')}</Pill></div>
    <div className="preview-body">
       <div className="preview-sidebar"><div className="preview-label">{t('WORKSPACE PREVIEW')}</div>{previewTabs.map(({ name, icon: Icon }) => <button type="button" aria-pressed={tab === name} key={name} onClick={() => setTab(name)}><Icon size={16} />{t(name)}</button>)}</div>
      <div className="preview-content">
         <div className="between"><div><p className="eyebrow"><Code2 size={15} /> {t('COMPUTER SCIENCE')}</p><h2>{t(tab)}</h2></div><Link className="text-link" to={tab === 'Knowledge Map' ? '/app/map?subject=cs' : tab === 'Adaptive Exams' ? '/app/exams?subject=cs' : '/app/planner'}>{backendMode ? t('Open workspace') : t('Open in demo')} <ArrowRight size={14} className="diagonal-arrow" /></Link></div>
        {tab === 'Knowledge Map' ? node ? <div className="preview-map">
          <div className="preview-network">
            {cs.slice(0, 6).map((concept) => <button type="button" key={concept.id} aria-pressed={node.id === concept.id} className={concept.mastery < 50 ? 'preview-node weak-node' : 'preview-node'} onClick={() => setActive(concept.id)}><i /><span>{concept.name}</span><strong>{concept.mastery}%</strong></button>)}
           </div><div className="preview-detail"><Pill tone={node.mastery < 50 ? 'weak' : 'mastered'}>{t('{{value}}% mastery', { value: node.mastery })}</Pill><h3>{node.name}</h3><p>{node.summary}</p><Link className="text-link" to={`/app/map?subject=cs&concept=${node.id}`}>{t('Explore concept')} <ArrowRight size={15} /></Link></div>
        </div> : <p className="muted">{t('Add Computer Science concepts in the workspace to preview mastery.')}</p> : tab === 'Adaptive Exams' ? <div className="preview-alternate"><ClipboardList size={27} /><div><h3>{t('Programming foundations diagnostic')}</h3><p>{t('Start at a difficulty you choose. The next question depends on the answer you give.')}</p><Progress value={metrics.subjects.find((subject) => subject.id === 'cs')?.mastery ?? 0} label={t('Current Computer Science mastery')} /></div><Button asChild variant="primary"><Link to="/app/exams?subject=cs">{t('Try the diagnostic')} <ArrowRight size={15} /></Link></Button></div> :
           <div className="preview-alternate"><CalendarDays size={27} /><div><h3>{t('Today’s study plan')}</h3><p>{t('{{done}} of {{total}} tasks complete', { done: metrics.dailyTasks.filter((task) => task.done).length, total: metrics.dailyTasks.length })}</p><Progress value={metrics.dailyTasks.length ? Math.round(metrics.dailyTasks.filter((task) => task.done).length / metrics.dailyTasks.length * 100) : 0} label={t('Daily plan progress')} /></div><Button asChild variant="primary"><Link to="/app/planner">{t('Open planner')} <ArrowRight size={15} /></Link></Button></div>}
      </div>
    </div>
  </div>
}

export default function LandingPage() {
  const { t } = useTranslation()
  const publicAppearance = usePublicAppearance()
  const demoAppearance = usePreferences()
  const { preferences: publicPrefs, set: setPublicPrefs } = backendMode ? publicAppearance : demoAppearance
  const paused = publicPrefs.motion
  const [heroPose, setHeroPose] = useState<'greeting' | 'idle'>('greeting')
  const [heroGlow, setHeroGlow] = useState(false)
  useEffect(() => {
    const timer = window.setTimeout(() => setHeroPose('idle'), 2400)
    return () => window.clearTimeout(timer)
  }, [])
  const workflow = useReveal<HTMLOListElement>()
  return <div className="public-shell landing np-landing">
    <a className="skip-link" href="#landing-content">{t('Skip to content')}</a>
    <header className="public-header np-nav"><Brand /><nav aria-label={t('Public navigation')} className="public-nav"><a href="#how-it-works">{t('How it works')}</a><a href="#features">{t('Features')}</a><a href="#showcase">{t('AI Tutor')}</a><a href="#accessibility">{t('Accessibility')}</a><a href="#faq">{t('FAQ')}</a></nav><div className="actions"><label className="auth-language np-nav-language"><Languages size={17} aria-hidden="true"/><span className="sr-only">{t('Language')}</span>
          <select value={publicPrefs.language} onChange={(event) => setPublicPrefs({ language: event.target.value as Language })}>
            {languages.map(({ code }) => <option key={code} value={code}>{code.toUpperCase()}</option>)}
          </select>
        </label><ThemeToggle publicPage /><Button variant="ghost" asChild className="landing-signin"><Link to="/auth/login">{t('Sign in')}</Link></Button><Button variant="primary" asChild><Link to={backendMode ? '/auth/register' : '/app'}>{t(backendMode ? 'Create account' : 'Enter demo')} <ArrowRight size={16} /></Link></Button></div></header>
    <main id="landing-content" tabIndex={-1}>
      <section className="np-hero">
        <div className="np-hero-glow" aria-hidden="true" />
        <div className="np-hero-type" aria-hidden="true">NEUROLEARN</div>
        <div className="np-hero-grid">
          <div className="np-hero-copy">
            <Pill tone="violet"><Sparkles size={15} /> {t('BUILT FOR RYZE HACKS 2026')}</Pill>
            <h1>{t('Learn smarter.')} <em>{t('Grow faster.')}</em></h1>
            <p>{t('Personalized learning that turns your material and practice into a clear plan: what to study next, and why.')}</p>
            <div className="actions">
              <Button variant="primary" asChild><Link to={backendMode ? '/auth/register' : '/app'}>{t('Get Started')} <ArrowRight size={18} /></Link></Button>
              <Button asChild><a href="#features">{t('Explore Features')} <ArrowDown size={17} /></a></Button>
            </div>
            <small>{backendMode ? t('Fictional preview below. An account is required to save your progress.') : t('Interactive demo with fictional data. No account required.')}</small>
          </div>
          <div className="np-hero-stage" onMouseEnter={() => setHeroGlow(true)} onMouseLeave={() => setHeroGlow(false)} data-glow={heroGlow}>
            <MascotStage state={heroPose} tracking idleRoam paused={paused} />
          </div>
          <ul className="np-hero-indicators">{heroIndicators.map(({ label, icon: Icon }) => <li key={label}><span className="icon-box tone-violet"><Icon size={17} /></span>{t(label)}</li>)}</ul>
        </div>
      </section>

      <section className="np-strip" aria-label={t('Platform capabilities')}>
        <div className="np-strip-track">{[...capabilityStrip, ...capabilityStrip].map((item, index) => <span key={index}>{item === 'EN · AZ · TR' ? item : t(item)}</span>)}</div>
      </section>

      <Reveal className="landing-section np-about" aria-labelledby="about-heading">
        <p className="eyebrow">{t('ABOUT NEUROLEARN')}</p>
        <h2 id="about-heading">{t('Not a chatbot wrapper. A full adaptive-learning loop.')}</h2>
        <p className="np-lede">{t('NeuroLearn connects what you study to what you actually need to practice next - extracting concepts from your material, running short diagnostics, mapping prerequisites, and scheduling focused review around your real deadlines.')}</p>
        <div className="np-pillars">
          <div><Shield size={20} /><h3>{t('Deterministic at the core')}</h3><p>{t('Scoring, mastery and schedules are computed by the app - AI explains and suggests, it never decides your grade.')}</p></div>
          <div><Network size={20} /><h3>{t('Explainable')}</h3><p>{t('Every hint and citation is checked against material actually retrieved for you, not invented.')}</p></div>
          <div><Languages size={20} /><h3>{t('Built for your workspace')}</h3><p>{t('English, Azerbaijani and Turkish, with accessibility preferences that apply across every page.')}</p></div>
        </div>
      </Reveal>

      <section className="landing-section np-features" id="features">
        <div className="section-intro"><p className="eyebrow">{t('THE LEARNING WORKSPACE')}</p><h2>{t('One place for the work between classes.')}</h2></div>
        <div className="np-feature-grid">{coreFeatures.map(({ name, detail, icon: Icon, to, tone }) => <Reveal key={name} className={`panel np-feature-card tone-${tone}`}>
          <span className="icon-box np-feature-icon"><Icon size={22} /></span><h3>{t(name)}</h3><p>{t(detail)}</p><Link to={to} className="text-link">{t('Open')} {t(name)} <ArrowRight size={16} /></Link>
        </Reveal>)}</div>
      </section>

      <Reveal as="section" className="landing-section np-workflow-section" id="how-it-works">
        <div className="section-intro"><p className="eyebrow">{t('THE ADAPTIVE LEARNING CYCLE')}</p><h2>{t('Less guessing. More focused practice.')}</h2><p>{t('Rereading notes can feel productive without showing what you’ve missed. NeuroLearn connects your material and assessment results to the next action.')}</p></div>
        <ol ref={workflow.ref} className={`np-workflow ${workflow.className}`}>{stages.map(({ name, detail, icon: Icon }, index) => <li key={name} style={{ transitionDelay: `${index * 60}ms` }}><span className="icon-box tone-violet"><Icon size={18} /></span><small>0{index + 1}</small><h3>{t(name)}</h3><p>{t(detail)}</p></li>)}</ol>
      </Reveal>

      <Reveal as="section" className="landing-section np-showcase" id="showcase" aria-labelledby="tutor-showcase-heading">
        <div className="np-showcase-copy"><p className="eyebrow"><MessageSquare size={15} /> {t('AI TUTOR')}</p><h2 id="tutor-showcase-heading">{t('A hint, not a shortcut.')}</h2>
          <p>{t('The tutor grounds its answers in the concept or document you’re working on, and shows which source backed a claim - never a citation it can’t verify.')}</p>
          <Link to="/app/tutor" className="text-link">{t('Try the AI Tutor')} <ArrowRight size={16} /></Link>
        </div>
        <div className="np-showcase-visual np-chat-mock" aria-hidden="true">
          <div className="np-chat-bubble np-chat-user">{t('What does this loop actually do?')}</div>
          <div className="np-chat-bubble np-chat-bot"><strong>{t('NeuroLearn Tutor')}</strong><p>{t('It counts down from n to 0, adding each value - try tracing i for n = 3 on paper.')}</p><span className="citation"><BookOpen size={14} /> {t('Week 3 notes · p.2')}</span></div>
        </div>
      </Reveal>

      <Reveal as="section" className="landing-section np-showcase np-showcase-reverse" aria-labelledby="documents-showcase-heading">
        <div className="np-showcase-visual np-doc-mock" aria-hidden="true">
          <div className="np-doc-row"><FileText size={18} /><span>lecture-notes.pdf</span><Pill tone="mastered">{t('Completed')}</Pill></div>
          <div className="np-doc-row"><ScanText size={18} /><span>scanned-handout.pdf</span><Pill tone="violet">{t('OCR')}</Pill></div>
          <div className="np-doc-row"><Layers size={18} /><span>{t('3 concepts suggested')}</span></div>
        </div>
        <div className="np-showcase-copy"><p className="eyebrow"><ScanText size={15} /> {t('SMART DOCUMENTS')}</p><h2 id="documents-showcase-heading">{t('Upload it once. Use it everywhere.')}</h2>
          <p>{t('Documents are extracted for text - including scanned pages - then offered as suggested concepts you review and confirm before anything is added to your subjects.')}</p>
          <Link to="/app/documents" className="text-link">{t('Open Smart Documents')} <ArrowRight size={16} /></Link>
        </div>
      </Reveal>

      <Reveal as="section" className="landing-section np-map-section" aria-labelledby="map-showcase-heading">
        <div className="section-intro"><p className="eyebrow"><Network size={15} /> {t('KNOWLEDGE MAP')}</p><h2 id="map-showcase-heading">{t('See what a concept depends on.')}</h2><p>{t('Hover a concept below to see its prerequisites and what it unlocks - this is illustrative example data, not your own map.')}</p></div>
        <KnowledgeMapPreview />
      </Reveal>

      <Reveal as="section" className="landing-section np-exams" aria-labelledby="exams-heading">
        <div className="np-showcase-copy"><p className="eyebrow"><ClipboardList size={15} /> {t('ADAPTIVE EXAMS')}</p><h2 id="exams-heading">{t('Practice that meets you where you are.')}</h2>
          <p>{t('Start a diagnostic or focused practice session at a difficulty you choose. Two consecutive right or wrong answers nudge the next question up or down.')}</p>
          <Link to="/app/exams" className="text-link">{t('Try an assessment')} <ArrowRight size={16} /></Link>
        </div>
        <div className="np-difficulty-ladder" aria-hidden="true"><span>{t('Intro')}</span><span className="np-rung-active">{t('Standard')}</span><span>{t('Challenge')}</span></div>
      </Reveal>

      <section className="landing-section np-trio">
        <div className="section-intro"><p className="eyebrow">{t('BETWEEN SESSIONS')}</p><h2>{t('Plan it, review it, time it.')}</h2></div>
        <div className="np-feature-grid">{studyTrio.map(({ name, detail, icon: Icon, to }) => <Reveal key={name} className="panel np-feature-card"><span className="icon-box np-feature-icon"><Icon size={22} /></span><h3>{t(name)}</h3><p>{t(detail)}</p><Link to={to} className="text-link">{t('Open')} {t(name)} <ArrowRight size={16} /></Link></Reveal>)}</div>
      </section>

      <Reveal as="section" className="landing-section landing-access np-access" id="accessibility">
        <div><p className="eyebrow"><Accessibility size={18} /> {t('ACCESSIBLE BY DESIGN')}</p><h2>{t('Make the workspace work for you.')}</h2><p>{t('Adjust text size, contrast and reading spacing. Browse your concepts in a keyboard-accessible list or try the simplified reader and browser speech tools.')}</p>
          <div className="np-lang-row">{['EN', 'AZ', 'TR'].map((lang) => <Pill key={lang}><Languages size={13} /> {lang}</Pill>)}</div>
        </div>
        <Button asChild><Link to="/app/accessibility">{t('Explore accessibility')} <ArrowRight size={17} /></Link></Button>
      </Reveal>

      <Reveal as="section" className="landing-section" aria-label={t('Platform preview')}><div className="section-intro"><p className="eyebrow">{t('ACTUAL PLATFORM PREVIEW')}</p><h2>{t('Not a mockup - the real interface.')}</h2></div><Preview /></Reveal>

      <Reveal as="section" className="landing-section np-faq" id="faq">
        <div className="section-intro"><p className="eyebrow">{t('FAQ')}</p><h2>{t('Before you ask.')}</h2></div>
        <div className="np-faq-list">{faqItems.map(({ q, a }) => <details key={q} className="np-faq-item"><summary>{t(q)}</summary><p>{t(a)}</p></details>)}</div>
      </Reveal>

      <Reveal as="section" className="landing-section landing-cta np-cta"><p className="eyebrow">{t('START WITH ONE CONCEPT')}</p><h2>{t('What will you work on today?')}</h2><Button variant="primary" asChild><Link to={backendMode ? '/auth/register' : '/app'}>{t(backendMode ? 'Get Started' : 'Enter the demo')} <ArrowRight size={17} /></Link></Button></Reveal>
    </main>
    <footer className="public-footer np-footer">
      <div className="np-footer-grid">
        <div className="np-footer-brand"><Brand /><p>{t('Personalized learning that turns material and practice into a clear plan.')}</p></div>
        <div><p className="np-footer-heading">{t('Product')}</p><Link to="/app/tutor">{t('AI Tutor')}</Link><Link to="/app/documents">{t('Smart Documents')}</Link><Link to="/app/map">{t('Knowledge Map')}</Link><Link to="/app/exams">{t('Adaptive Exams')}</Link></div>
        <div><p className="np-footer-heading">{t('Workspace')}</p><Link to="/auth/login">{backendMode ? t('Sign in') : t('Demo sign-in')}</Link><Link to="/app/settings">{t('Workspace settings')}</Link><Link to="/app/accessibility">{t('Accessibility')}</Link></div>
      </div>
      <div className="np-footer-bottom"><p>{t('Team Inception · Ryze Hacks 2026')}</p></div>
    </footer>
  </div>
}
