import {
  Bot, BookOpenCheck, ClipboardList, LayoutDashboard, Megaphone, MessageSquare, Moon, ScrollText,
  ServerCog, Settings2, ShieldCheck, Sun, Users, UsersRound, Menu, X, LogOut,
} from 'lucide-react'
import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { NavLink, useLocation } from 'react-router-dom'
import { Button, cn } from '../../components/ui'
import { NotificationBell } from '../../components/NotificationBell'
import { useAdminAuth } from './auth'
import { adminLanguages, useAdminPreferences } from './preferences'
import { useAdminT } from './i18n'
import { Badge, roleTone } from './components'

const navigation = [
  { path: '', label: 'Overview', icon: LayoutDashboard, end: true },
  { path: '/users', label: 'Users', icon: Users, end: false },
  { path: '/roles', label: 'Roles & permissions', icon: ShieldCheck, end: false },
  { path: '/teachers', label: 'Teachers', icon: UsersRound, end: false },
  { path: '/ai', label: 'AI management', icon: Bot, end: false },
  { path: '/documents', label: 'Documents & learning', icon: BookOpenCheck, end: false },
  { path: '/health', label: 'System health', icon: ServerCog, end: false },
  { path: '/audit', label: 'Audit log', icon: ScrollText, end: false },
  { path: '/announcements', label: 'Announcements', icon: Megaphone, end: false },
  { path: '/feedback', label: 'Feedback', icon: MessageSquare, end: false },
  { path: '/settings', label: 'Settings', icon: Settings2, end: false },
]

export default function AdminLayout({ children, base = '/admin' }: { children: ReactNode; base?: string }) {
  const t = useAdminT()
  const location = useLocation()
  const { account, context, signOut } = useAdminAuth()
  const { theme, language, setTheme, setLanguage } = useAdminPreferences()
  const [open, setOpen] = useState(false)
  const menu = useRef<HTMLButtonElement>(null)
  const close = useRef<HTMLButtonElement>(null)
  const main = useRef<HTMLDivElement>(null)
  useEffect(() => { setOpen(false) }, [location.pathname])
  useEffect(() => {
    if (!open) return
    const pane = main.current
    const trigger = menu.current
    if (pane) pane.inert = true
    close.current?.focus()
    const escape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setOpen(false)
    }
    const breakpoint = window.matchMedia('(max-width: 1040px)')
    const closeOnDesktop = (event: MediaQueryListEvent) => { if (!event.matches) setOpen(false) }
    document.addEventListener('keydown', escape)
    breakpoint.addEventListener('change', closeOnDesktop)
    return () => {
      if (pane) pane.inert = false
      document.removeEventListener('keydown', escape)
      breakpoint.removeEventListener('change', closeOnDesktop)
      trigger?.focus()
    }
  }, [open])
  const entries = useMemo(() => navigation.map((item) => ({ ...item, to: `${base}${item.path}` })), [base])
  const current = entries.find((item) => item.end ? location.pathname === item.to : location.pathname.startsWith(item.to))

  return <div className="admin-shell">
    <a className="admin-skip" href="#admin-content">{t('Skip to content')}</a>
    {open && <div className="admin-scrim" aria-hidden="true" onClick={() => setOpen(false)} />}
    <aside id="admin-sidebar" className={cn('admin-sidebar', open && 'admin-sidebar-open')} aria-label={t('Administration')}>
      <div className="admin-brand">
        <div className="admin-brand-mark"><Bot size={21} aria-hidden="true" /></div>
        <div><strong>{context?.platformName || 'NeuroLearn AI'}</strong><span>{t('Administration')}</span></div>
        <Button ref={close} size="icon" variant="ghost" className="admin-sidebar-close" aria-label={t('Close menu')} onClick={() => setOpen(false)}><X size={18} /></Button>
      </div>
      <nav className="admin-nav">
        {entries.map(({ to, label, icon: Icon, end }) => <NavLink key={to} to={to} end={end}
          className={({ isActive }) => cn('admin-nav-link', isActive && 'admin-nav-active')}>
          <Icon size={17} aria-hidden="true" /><span>{t(label)}</span>
        </NavLink>)}
      </nav>
      <div className="admin-sidebar-footer">
        <div className="admin-identity">
          <span className="admin-avatar" aria-hidden="true">{(account?.displayName || account?.roles[0] || 'A').slice(0, 1).toUpperCase()}</span>
          <div><strong>{account?.displayName || t('Administrator')}</strong><span>{account?.roles.filter((role) => role === 'Administrator' || role === 'SuperAdmin').map((role) => t(role)).join(' · ')}</span></div>
        </div>
        <Button variant="ghost" size="small" onClick={() => void signOut()}><LogOut size={15} />{t('Sign out')}</Button>
      </div>
    </aside>

    <div className="admin-main" ref={main}>
      <header className="admin-topbar">
        <Button ref={menu} size="icon" variant="ghost" className="admin-menu-button" aria-label={t('Open menu')} aria-expanded={open} aria-controls="admin-sidebar" onClick={() => setOpen(true)}><Menu size={20} /></Button>
        <div className="admin-topbar-title"><ClipboardList size={16} aria-hidden="true" /><span>{t(current?.label || 'Overview')}</span></div>
        <div className="admin-topbar-actions">
          {account && <NotificationBell key={account.userId} owner={account.userId} language={language} />}
          <label className="admin-language">
            <span className="sr-only">{t('Language')}</span>
            <select value={language} aria-label={t('Language')} onChange={(event) => setLanguage(event.target.value as typeof language)}>
              {adminLanguages.map(({ code, name }) => <option key={code} value={code}>{name}</option>)}
            </select>
          </label>
          <Button size="icon" variant="ghost" aria-label={t('Theme')} title={t('Theme')}
            onClick={() => setTheme(theme === 'dark' ? 'light' : 'dark')}>
            {theme === 'dark' ? <Sun size={18} /> : <Moon size={18} />}
          </Button>
          <Badge tone={roleTone(account?.roles.includes('SuperAdmin') ? 'SuperAdmin' : 'Administrator')}>
            {t(account?.roles.includes('SuperAdmin') ? 'SuperAdmin' : 'Administrator')}
          </Badge>
        </div>
      </header>
      <main id="admin-content" className="admin-content" tabIndex={-1}>
        {/* Keying on the route replays the short entrance transition without
            remounting the sidebar or re-fetching any page data. */}
        <div className="admin-view" key={location.pathname}>{children}</div>
      </main>
    </div>
  </div>
}
