import * as Dropdown from '@radix-ui/react-dropdown-menu'
import { useQuery } from '@tanstack/react-query'
import { Accessibility, Bell, BookOpen, CalendarDays, ChartNoAxesCombined, ChevronDown, ChevronRight, ChevronsUpDown, ClipboardList, FileText, Globe2, GraduationCap, Languages, Layers, LayoutDashboard, LogOut, Menu, MessageSquare, Moon, Network, PanelLeftClose, PanelLeftOpen, Search, Settings, Sun, Timer, User, X } from 'lucide-react'
import { Suspense, useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { Brand } from '../components/Brand'
import { GalaxySky } from '../components/GalaxySky'
import { Button, ErrorState, Modal, Pill, Skeleton, cn } from '../components/ui'
import { displayDay } from '../domain/learning'
import { learningMetrics } from '../domain/metrics'
import { languages, usePreferences, usePublicAppearance } from './preferences'
import { isTeacher } from '../services/roles'
import { notifyApiError, useAccount, useApp, useWorkspace } from './store'
import { backendMode, http } from '../services/http'

const groups = [
  { title: 'Workspace', entries: [
    { name: 'Overview', path: '/app', icon: LayoutDashboard },
    { name: 'My Subjects', path: '/app/subjects', icon: BookOpen },
    { name: 'Smart Documents', path: '/app/documents', icon: FileText },
  ] },
  { title: 'Learning tools', entries: [
    { name: 'AI Tutor', path: '/app/tutor', icon: MessageSquare },
    { name: 'Adaptive Exams', path: '/app/exams', icon: ClipboardList },
    { name: 'Knowledge Map', path: '/app/map', icon: Network },
    { name: 'Flashcards', path: '/app/flashcards', icon: Layers },
  ] },
  { title: 'Productivity', entries: [
    { name: 'Study Planner', path: '/app/planner', icon: CalendarDays },
    { name: 'Focus Zone', path: '/app/focus', icon: Timer },
    { name: 'Learning Analytics', path: '/app/analytics', icon: ChartNoAxesCombined },
  ] },
  { title: 'Preferences', entries: [
    { name: 'Accessibility', path: '/app/accessibility', icon: Accessibility },
    { name: 'Teacher Portal', path: '/app/teacher', icon: GraduationCap },
    { name: 'Settings', path: '/app/settings', icon: Settings },
  ] },
]
const pages = groups.flatMap((group) => group.entries)

export function ThemeToggle({ publicPage = false }: { publicPage?: boolean }) {
  const { t } = useTranslation()
  const workspace = usePreferences()
  const publicAppearance = usePublicAppearance()
  const { preferences, set } = backendMode && publicPage ? publicAppearance : workspace
  const Icon = preferences.theme === 'light' ? Moon : Sun
  return <Button size="icon" variant="ghost" aria-label={t('Toggle theme')} aria-pressed={preferences.theme === 'dark'} onClick={() => set({ theme: preferences.theme === 'light' ? 'dark' : 'light' })}><Icon size={19} /></Button>
}

function Navigation({ compact = false, close }: { compact?: boolean; close?: () => void }) {
  const { t } = useTranslation()
  return <nav className="side-nav" aria-label={t('Student workspace')}>{groups.map((group) => <div className="nav-group" key={group.title}>
    <p>{t(group.title)}</p>{group.entries.map(({ name, path, icon: Icon }) => <NavLink key={path} end to={path} onClick={close} aria-label={t(name)} title={compact ? t(name) : undefined} className={({ isActive }) => cn('side-link', isActive && 'active')}><Icon size={18} strokeWidth={1.75} /><span className="side-link-label">{t(name)}</span></NavLink>)}
  </div>)}</nav>
}

export default function Shell() {
  const { t } = useTranslation()
  const workspace = useWorkspace()
  const account = useAccount()
  const { preferences, set } = usePreferences()
  const location = useLocation()
  const navigate = useNavigate()
  const compact = preferences.sidebarCompact
  const [drawer, setDrawer] = useState(false)
  const [search, setSearch] = useState(false)
  const [term, setTerm] = useState('')
  const [notifications, setNotifications] = useState(false)
  const [seen, setSeen] = useState(false)
  const main = useRef<HTMLElement>(null)
  const previousPath = useRef(location.pathname)
  const deadlines = preferences.notifications ? learningMetrics(workspace).upcoming : []
  const inbox = useQuery({ queryKey: ['notifications'], queryFn: http.notifications, enabled: backendMode && (preferences.notifications || notifications),
    refetchInterval: preferences.notifications ? 45_000 : false })
  const profile = workspace.profile?.name || (backendMode ? t('Student workspace') : 'Alex Morgan')
  const initials = profile.trim().split(/\s+/).slice(0, 2).map((name) => name.charAt(0).toUpperCase()).join('')
  const role = backendMode ? t(account && isTeacher(account) ? 'Teacher' : 'Student') : t('Demo student')
  const page = pages.find((item) => item.path === location.pathname.replace(/\/$/, ''))
  const items = [
    ...pages.map(({ name, path, icon }) => ({ name: t(name), path, icon, category: t('Workspace') })),
    ...workspace.subjects.map((subject) => ({ name: subject.name, path: `/app/subjects?subject=${subject.id}`, icon: BookOpen, category: t('My Subjects') })),
    ...workspace.concepts.map((concept) => ({ name: concept.name, path: `/app/map?subject=${concept.subjectId}&concept=${concept.id}`, icon: Network, category: t('Knowledge Map') })),
    ...workspace.documents.map((doc) => ({ name: doc.name, path: `/app/documents?document=${doc.id}`, icon: FileText, category: t('Smart Documents') })),
  ].filter((item) => `${item.name} ${item.category}`.toLocaleLowerCase().includes(term.trim().toLocaleLowerCase())).slice(0, 14)
  const choose = (path: string) => { setSearch(false); setTerm(''); navigate(path) }
  async function signOut() {
    try { await http.logout(); useApp.getState().signedOut() }
    catch (error) { notifyApiError(error) }
  }
  async function markRead(id?: string) {
    try { await http.markRead(id); await inbox.refetch() }
    catch (error) { notifyApiError(error) }
  }
  useEffect(() => {
    const shortcut = (event: KeyboardEvent) => {
      if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault()
        setSearch((open) => !open)
      }
    }
    window.addEventListener('keydown', shortcut)
    return () => window.removeEventListener('keydown', shortcut)
  }, [])
  useEffect(() => {
    if (previousPath.current !== location.pathname) {
      previousPath.current = location.pathname
      main.current?.focus()
    }
  }, [location.pathname])
  return <div className={cn('shell', compact && 'shell-compact')}>
    <a className="skip-link" href="#main-content">{t('Skip to content')}</a>
    <aside className="sidebar galaxy-sidebar">
      <GalaxySky reducedMotion={preferences.motion} />
      <div className="sidebar-brand"><Brand to="/app" /></div>
      <Navigation compact={compact} />
      <Dropdown.Root><Dropdown.Trigger asChild>
        <button type="button" className="sidebar-footer sidebar-profile" aria-label={t('Sidebar profile menu')}>
          <span className="avatar sidebar-avatar">{initials || <User size={16} />}</span>
          <span className="sidebar-footer-label profile-name"><strong>{profile}</strong><small>{role}</small></span>
          <ChevronsUpDown size={15} className="sidebar-footer-label profile-chevron" />
        </button>
      </Dropdown.Trigger>
        <Dropdown.Portal><Dropdown.Content className="dropdown-content sidebar-profile-menu" side="top" align="start" sideOffset={10}>
          <Dropdown.Label className="dropdown-label">{profile}<small>{role}</small></Dropdown.Label>
          <Dropdown.Item asChild className="dropdown-item"><Link to="/app/settings#account"><User size={15} />{t('My Profile')}</Link></Dropdown.Item>
          <Dropdown.Item asChild className="dropdown-item"><Link to="/app/settings"><Settings size={15} />{t('Settings')}</Link></Dropdown.Item>
          <Dropdown.Sub>
            <Dropdown.SubTrigger className="dropdown-item"><Languages size={15} />{t('Language')}</Dropdown.SubTrigger>
            <Dropdown.Portal><Dropdown.SubContent className="dropdown-content" sideOffset={4}>
              <Dropdown.RadioGroup value={preferences.language} onValueChange={(code) => { const selected = languages.find((language) => language.code === code); if (selected) set({ language: selected.code }) }}>
                {languages.map((language) => <Dropdown.RadioItem key={language.code} className="dropdown-item" value={language.code}><Dropdown.ItemIndicator>✓</Dropdown.ItemIndicator>{language.name}</Dropdown.RadioItem>)}
              </Dropdown.RadioGroup>
            </Dropdown.SubContent></Dropdown.Portal>
          </Dropdown.Sub>
          <Dropdown.Item className="dropdown-item" onSelect={(event) => { event.preventDefault(); set({ theme: preferences.theme === 'light' ? 'dark' : 'light' }) }}>
            {preferences.theme === 'light' ? <Moon size={15} /> : <Sun size={15} />}{t(preferences.theme === 'light' ? 'Dark' : 'Light')}
          </Dropdown.Item>
          {backendMode && <Dropdown.Item className="dropdown-item dropdown-item-danger" onSelect={() => void signOut()}><LogOut size={15} />{t('Sign out')}</Dropdown.Item>}
        </Dropdown.Content></Dropdown.Portal>
      </Dropdown.Root>
    </aside>
    <div className="shell-main">
      <header className="topbar">
        <div className="topbar-left">
          <Button size="icon" variant="ghost" className="desktop-toggle" aria-label={compact ? 'Expand sidebar' : 'Collapse sidebar'} aria-expanded={!compact} onClick={() => set({ sidebarCompact: !compact })}>{compact ? <PanelLeftOpen size={19} /> : <PanelLeftClose size={19} />}</Button>
          <Button size="icon" variant="ghost" className="mobile-toggle" aria-label={t('Open menu')} onClick={() => setDrawer(true)}><Menu size={21} /></Button>
          <nav className="breadcrumbs" aria-label="Breadcrumb"><Link to="/app">{t('Workspace')}</Link><ChevronRight size={13} /><span aria-current="page">{page ? t(page.name) : 'Page'}</span></nav>
        </div>
        <div className="topbar-right">
          <Button className="search-trigger" aria-label={t('Search workspace')} onClick={() => setSearch(true)}><Search size={17} /><span>{t('Search anything…')}</span><kbd>Ctrl K</kbd></Button>
          <ThemeToggle />
          <Dropdown.Root><Dropdown.Trigger asChild><Button size="icon" variant="ghost" aria-label={t('Language')}><Globe2 size={18} /></Button></Dropdown.Trigger>
            <Dropdown.Portal><Dropdown.Content className="dropdown-content" align="end" sideOffset={10}><Dropdown.Label className="dropdown-label">{t('Language')}</Dropdown.Label><Dropdown.RadioGroup value={preferences.language} onValueChange={(code) => { const selected = languages.find((language) => language.code === code); if (selected) set({ language: selected.code }) }}>{languages.map((language) => <Dropdown.RadioItem key={language.code} className="dropdown-item" value={language.code}><Dropdown.ItemIndicator>✓</Dropdown.ItemIndicator>{language.name}</Dropdown.RadioItem>)}</Dropdown.RadioGroup></Dropdown.Content></Dropdown.Portal>
          </Dropdown.Root>
          <Button size="icon" variant="ghost" className="bell-button" aria-label={t('Notifications')} onClick={() => { setNotifications(true); setSeen(true) }}><Bell size={19} />{(backendMode ? !!inbox.data?.unread : !seen && !!deadlines.length) && <i />}</Button>
          <Dropdown.Root><Dropdown.Trigger asChild><Button className="profile-trigger" variant="ghost" aria-label="Profile menu"><span className="avatar">{initials}</span><span className="profile-name"><strong>{profile}</strong><small>{t(backendMode ? 'Workspace' : 'Demo student')}</small></span><ChevronDown size={14} className="profile-chevron" /></Button></Dropdown.Trigger>
            <Dropdown.Portal><Dropdown.Content className="dropdown-content" align="end" sideOffset={10}>
              <Dropdown.Label className="dropdown-label">{profile}</Dropdown.Label>
              <Dropdown.Item asChild className="dropdown-item"><Link to="/app/settings">{t('Settings')}</Link></Dropdown.Item>
              <Dropdown.Item asChild className="dropdown-item"><Link to="/app/accessibility">{t('Accessibility')}</Link></Dropdown.Item>
              {backendMode ? <Dropdown.Item className="dropdown-item" onSelect={() => void signOut()}>Sign out</Dropdown.Item>
                : <Dropdown.Item asChild className="dropdown-item"><Link to="/auth/login">Switch demo profile</Link></Dropdown.Item>}
              <Dropdown.Item asChild className="dropdown-item"><Link to="/">Public site</Link></Dropdown.Item>
            </Dropdown.Content></Dropdown.Portal>
          </Dropdown.Root>
        </div>
      </header>
      <main ref={main} id="main-content" tabIndex={-1} className="main-content"><Suspense fallback={<Skeleton label="Loading workspace page" />}><Outlet key={location.pathname === '/app/tutor' || location.pathname === '/app/exams' ? location.search : undefined} /></Suspense></main>
    </div>
    <Modal open={drawer} onOpenChange={setDrawer} title={t('Student workspace')} description="Navigate to another area of NeuroLearn." contentClassName="galaxy-sidebar galaxy-drawer">
      <GalaxySky reducedMotion={preferences.motion} />
      <Navigation close={() => setDrawer(false)} />
    </Modal>
    <Modal open={search} onOpenChange={(open) => { setSearch(open); if (!open) setTerm('') }} title={t('Search workspace')} description="Find pages, subjects, concepts and documents.">
      <form onSubmit={(event) => { event.preventDefault(); if (items[0]) choose(items[0].path) }}><label className="search-input"><Search size={18} /><span className="sr-only">{t('Search workspace')}</span><input autoFocus placeholder={t('Search anything…')} value={term} onChange={(event) => setTerm(event.target.value)} /><Button type="button" size="icon" variant="ghost" aria-label="Clear search" onClick={() => setTerm('')}><X size={15} /></Button></label></form>
      <div className="search-results">{items.length ? items.map(({ name, category, icon: Icon, path }) => <button className="row search-result" type="button" key={path} onClick={() => choose(path)}><span className="row-label"><Icon size={17} />{name}</span><small>{category}</small></button>) : <p className="muted">No matching pages or records.</p>}</div>
    </Modal>
    <Modal open={notifications} onOpenChange={setNotifications} title={t('Notifications')} description={backendMode ? 'Updates from your learning workspace.' : 'Upcoming deadlines from your local study planner.'}>
      {backendMode ? inbox.isPending ? <Skeleton label="Loading notifications" /> : inbox.isError ? <ErrorState message="Could not load notifications." retry={() => void inbox.refetch()} />
        : inbox.data.items.length ? <div className="rows">
          {!!inbox.data.unread && <Button size="small" onClick={() => void markRead()}>Mark all as read</Button>}
          {inbox.data.items.map((item) => <div className="row" key={item.id}><strong>{item.title}</strong>
            {item.readAt ? <Pill>Read</Pill> : <Button size="small" onClick={() => void markRead(item.id)}>Mark as read</Button>}</div>)}
        </div> : <p className="muted">You’re all caught up.</p>
        : deadlines.length ? <div className="rows">{deadlines.map((task) => <Link className="row" key={task.id} to={`/app/planner?date=${task.date}`} onClick={() => setNotifications(false)}><strong>{task.title}</strong><Pill>{displayDay(task.date)}</Pill></Link>)}</div> : <p className="muted">{preferences.notifications ? 'You’re all caught up.' : 'Deadline notifications are disabled in Settings.'}</p>}
    </Modal>
  </div>
}
