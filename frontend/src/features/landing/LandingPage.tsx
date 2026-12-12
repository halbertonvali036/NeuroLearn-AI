import { Accessibility, ArrowDown, ArrowRight, BookOpen, CalendarDays, Check, ClipboardList, Code2, FileText, Layers, Map, MessageSquare, Network, Sparkles, Target } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { ThemeToggle } from '../../app/Shell'
import { usePublicAppearance } from '../../app/preferences'
import { useWorkspace } from '../../app/store'
import { Brand } from '../../components/Brand'
import { MascotStage } from '../../components/MascotStage'
import { Button, Pill, Progress } from '../../components/ui'
import { learningMetrics } from '../../domain/metrics'
import { createFixture } from '../../data/fixtures'
import { backendMode } from '../../services/http'

const previewTabs = [
  { name: 'Knowledge Map', icon: Network },
  { name: 'Adaptive Exams', icon: ClipboardList },
  { name: 'Study Planner', icon: CalendarDays },
] as const
const stages = [
  { name: 'Study material', detail: 'Start with class notes or a subject you’re working on.', icon: FileText },
  { name: 'Concept extraction', detail: 'See the ideas and prerequisites behind a topic.', icon: Layers },
  { name: 'Diagnostic', detail: 'Answer short questions that adapt to your responses.', icon: ClipboardList },
  { name: 'Knowledge Map', detail: 'See which concepts are solid and where to focus.', icon: Network },
  { name: 'Personalized plan', detail: 'Make room for practice around classes and deadlines.', icon: CalendarDays },
  { name: 'Practice', detail: 'Use focused questions, tutor hints and flashcards.', icon: Target },
  { name: 'Reassessment', detail: 'Check what has changed and adjust your next step.', icon: Check },
]

function Preview() {
  const current = useWorkspace()
  const [sample] = useState(() => backendMode ? createFixture() : undefined)
  const workspace = sample ?? current
  const metrics = learningMetrics(workspace)
  const [tab, setTab] = useState<(typeof previewTabs)[number]['name']>('Knowledge Map')
  const [active, setActive] = useState('loops')
  const cs = workspace.concepts.filter((concept) => concept.subjectId === 'cs')
  const node = cs.find((concept) => concept.id === active) ?? cs[0]
  return <div className="preview-frame" id="product-preview">
    <div className="preview-top"><span><i /><i /><i /></span><span>NeuroLearn / Student workspace</span><Pill tone="violet">{backendMode ? 'FICTIONAL PREVIEW' : 'LIVE DEMO'}</Pill></div>
    <div className="preview-body">
      <div className="preview-sidebar"><div className="preview-label">WORKSPACE PREVIEW</div>{previewTabs.map(({ name, icon: Icon }) => <button type="button" aria-pressed={tab === name} key={name} onClick={() => setTab(name)}><Icon size={16} />{name}</button>)}</div>
      <div className="preview-content">
        <div className="between"><div><p className="eyebrow"><Code2 size={15} /> COMPUTER SCIENCE</p><h2>{tab}</h2></div><Link className="text-link" to={tab === 'Knowledge Map' ? '/app/map?subject=cs' : tab === 'Adaptive Exams' ? '/app/exams?subject=cs' : '/app/planner'}>{backendMode ? 'Open workspace' : 'Open in demo'} <ArrowUp /></Link></div>
        {tab === 'Knowledge Map' ? node ? <div className="preview-map">
          <div className="preview-network">
            {cs.slice(0, 6).map((concept) => <button type="button" key={concept.id} aria-pressed={node.id === concept.id} className={concept.mastery < 50 ? 'preview-node weak-node' : 'preview-node'} onClick={() => setActive(concept.id)}><i /><span>{concept.name}</span><strong>{concept.mastery}%</strong></button>)}
          </div><div className="preview-detail"><Pill tone={node.mastery < 50 ? 'weak' : 'mastered'}>{node.mastery}% mastery</Pill><h3>{node.name}</h3><p>{node.summary}</p><Link className="text-link" to={`/app/map?subject=cs&concept=${node.id}`}>Explore concept <ArrowRight size={15} /></Link></div>
        </div> : <p className="muted">Add Computer Science concepts in the workspace to preview mastery.</p> : tab === 'Adaptive Exams' ? <div className="preview-alternate"><ClipboardList size={27} /><div><h3>Programming foundations diagnostic</h3><p>Start at a difficulty you choose. The next question depends on the answer you give.</p><Progress value={metrics.subjects.find((subject) => subject.id === 'cs')?.mastery ?? 0} label="Current Computer Science mastery" /></div><Button asChild variant="primary"><Link to="/app/exams?subject=cs">Try the diagnostic <ArrowRight size={15} /></Link></Button></div> :
          <div className="preview-alternate"><CalendarDays size={27} /><div><h3>Today’s study plan</h3><p>{metrics.dailyTasks.filter((task) => task.done).length} of {metrics.dailyTasks.length} tasks complete</p><Progress value={metrics.dailyTasks.length ? Math.round(metrics.dailyTasks.filter((task) => task.done).length / metrics.dailyTasks.length * 100) : 0} label="Daily plan progress" /></div><Button asChild variant="primary"><Link to="/app/planner">Open planner <ArrowRight size={15} /></Link></Button></div>}
      </div>
    </div>
  </div>
}

function ArrowUp() { return <ArrowRight size={14} className="diagonal-arrow" /> }

export default function LandingPage() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const publicAppearance = usePublicAppearance((state) => state.preferences)
  const paused = backendMode ? publicAppearance.motion : workspace.preferences.motion
  return <div className="public-shell landing">
    <a className="skip-link" href="#landing-content">{t('Skip to content')}</a>
    <header className="public-header"><Brand /><nav aria-label="Public navigation" className="public-nav"><a href="#workflow">How it works</a><a href="#features">Features</a><a href="#accessibility">{t('Accessibility')}</a></nav><div className="actions"><ThemeToggle publicPage /><Button variant="ghost" asChild className="landing-signin"><Link to="/auth/login">{t('Sign in')}</Link></Button><Button variant="primary" asChild><Link to={backendMode ? '/auth/register' : '/app'}>{t(backendMode ? 'Create account' : 'Enter demo')} <ArrowRight size={16} /></Link></Button></div></header>
    <main id="landing-content" tabIndex={-1}>
      <section className="landing-hero">
        <div className="landing-grid" aria-hidden="true" />
        <div className="landing-display"><div className="landing-intro">
          <Pill tone="violet"><Sparkles size={15} /> BUILT FOR RYZE HACKS 2026</Pill>
          <h1>{t('Know what to study')} <em>{t('next.')}</em></h1>
          <p>{t('Turn class notes, practice and a busy schedule into a learning plan that shows where to focus and what you’ve improved.')}</p>
          <div className="actions"><Button variant="primary" asChild><Link to="/app">Explore the workspace <ArrowRight size={18} /></Link></Button><Button asChild><a href="#product-preview">See the product <ArrowDown size={17} /></a></Button></div>
          <small>{backendMode ? 'Fictional preview below. An account is required to save your progress.' : 'Interactive demo with fictional data. No account required.'}</small>
        </div><MascotStage state="reading" paused={paused}/></div>
        <Preview />
      </section>
      <section className="landing-section" id="workflow">
        <div className="section-intro"><p className="eyebrow">THE ADAPTIVE LEARNING CYCLE</p><h2>Less guessing. More focused practice.</h2><p>Rereading notes can feel productive without showing what you’ve missed. NeuroLearn connects your material and assessment results to the next action.</p></div>
        <ol className="workflow-grid">{stages.map(({ name, detail, icon: Icon }, index) => <li key={name}><span className="icon-box tone-violet"><Icon size={18} /></span><small>0{index + 1}</small><h3>{name}</h3><p>{detail}</p></li>)}</ol>
      </section>
      <section className="landing-section feature-section" id="features">
        <div className="section-intro"><p className="eyebrow">THE LEARNING WORKSPACE</p><h2>One place for the work between classes.</h2></div>
        <div className="feature-grid">
          <article className="panel"><span className="icon-box tone-violet"><Map size={22} /></span><h3>See your knowledge gaps</h3><p>Explore prerequisites and mastery. Complete a diagnostic to see your map change.</p><Link to="/app/map" className="text-link">Explore Knowledge Map <ArrowRight size={16} /></Link></article>
          <article className="panel"><span className="icon-box tone-blue"><MessageSquare size={22} /></span><h3>Get a hint when you’re stuck</h3><p>{backendMode ? 'Use your concepts and supported documents as context when a workspace AI provider is configured.' : 'Choose how much help you want. The demo tutor uses preset responses with concept or document context.'}</p><Link to="/app/tutor" className="text-link">{t(backendMode ? 'AI Tutor' : 'Try the demo tutor')} <ArrowRight size={16} /></Link></article>
          <article className="panel"><span className="icon-box tone-mastered"><BookOpen size={22} /></span><h3>Put study time to work</h3><p>Schedule practice for weaker concepts, review flashcards and log focus sessions.</p><Link to="/app/planner" className="text-link">Open Study Planner <ArrowRight size={16} /></Link></article>
        </div>
      </section>
      <section className="landing-section landing-access" id="accessibility"><div><p className="eyebrow"><Accessibility size={18} /> ACCESSIBLE BY DESIGN</p><h2>Make the workspace work for you.</h2><p>Adjust text size, contrast and reading spacing. Browse your concepts in a keyboard-accessible list or try the simplified reader and browser speech tools.</p></div><Button asChild><Link to="/app/accessibility">Explore accessibility <ArrowRight size={17} /></Link></Button></section>
      <section className="landing-section landing-cta"><p className="eyebrow">START WITH ONE CONCEPT</p><h2>What will you work on today?</h2><Button variant="primary" asChild><Link to="/app">{backendMode ? 'Open workspace' : 'Enter the demo'} <ArrowRight size={17} /></Link></Button></section>
    </main>
    <footer className="public-footer"><Brand /><p>Team Inception · Ryze Hacks 2026</p><div className="actions"><Link to="/auth/login">{backendMode ? 'Sign in' : 'Demo sign-in'}</Link><Link to="/app/settings">Workspace settings</Link></div></footer>
  </div>
}
