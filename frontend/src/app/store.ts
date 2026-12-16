import { create } from 'zustand'
import { createFixture } from '../data/fixtures'
import type { Workspace } from '../domain/models'
import { workspaceRepository } from '../services/mock'
import { backendMode, currentAccount, http, HttpProblem } from '../services/http'
import { queryClient } from './query'
import { withLanguageFallback } from './languages'

type Notice = { message: string; kind: 'success' | 'error'; id: number }
export type SessionAccount = { userId: string; displayName: string; roles: string[]; hasAvatar?: boolean; avatarVersion?: string | null; plan?: 'free' | 'pro' }
interface AppStore {
  workspace: Workspace
  account?: SessionAccount
  notice?: Notice
  update: (change: (current: Workspace) => Workspace) => void
  notify: (message: string, kind?: Notice['kind']) => void
  dismiss: () => void
  reset: () => void
  session: 'loading' | 'signedOut' | 'signedIn' | 'error'
  sessionError?: string
  refresh: () => Promise<void>
  restore: () => Promise<void>
  signedOut: () => void
}

const emptyWorkspace: Workspace = {
  profile: null, preferences: {
    theme: 'light', language: 'en', font: 100, contrast: false, motion: false, spacing: false, notifications: true,
    studyReminders: true, examReminders: true, planNotifications: true, announcements: true,
    preferredStudyMinutes: 25, sidebarCompact: false,
  },
  subjects: [], concepts: [], assessments: [], tasks: [], study: [], documents: [], decks: [], conversations: [],
}
let sessionRevision = 0
let latestLoad = 0
export const getSessionRevision = () => sessionRevision

export const useApp = create<AppStore>((set, get) => ({
  workspace: backendMode ? emptyWorkspace : withLanguageFallback(workspaceRepository.read()),
  session: backendMode ? 'loading' : 'signedIn',
  async refresh() {
    const revision = sessionRevision
    const request = ++latestLoad
    const workspace = withLanguageFallback(await http.workspace())
    if (revision === sessionRevision && request === latestLoad) set({ workspace, account: currentAccount(), session: 'signedIn', sessionError: undefined })
  },
  async restore() {
    set({ session: 'loading' })
    try { await get().refresh() }
    catch (error) {
      if (error instanceof HttpProblem && error.status === 401) get().signedOut()
      else set({ session: 'error', sessionError: error instanceof Error ? error.message : 'Could not restore your session.' })
    }
  },
  signedOut() {
    sessionRevision += 1
    queryClient.clear()
    set({ workspace: emptyWorkspace, account: undefined, session: 'signedOut', notice: undefined, sessionError: undefined })
  },
  update(change) {
    if (backendMode) {
      get().notify('This action is unavailable in backend mode.', 'error')
      return
    }
    const workspace = change(get().workspace)
    try {
      workspaceRepository.write(workspace)
      set({ workspace })
    } catch {
      set({ workspace })
      get().notify('Local storage is unavailable or full. Changes are kept until this page closes.', 'error')
    }
  },
  notify: (message, kind = 'success') => set({ notice: { message, kind, id: Date.now() } }),
  dismiss: () => set({ notice: undefined }),
  reset() {
    if (backendMode) return
    get().update(() => createFixture())
    if (get().notice?.kind !== 'error') get().notify('Demo workspace restored.')
  },
}))

export const useWorkspace = () => useApp((state) => state.workspace)
export const useAccount = () => useApp((state) => state.account)

export function notifyApiError(error: unknown) {
  const store = useApp.getState()
  if (error instanceof HttpProblem && error.status === 401) store.signedOut()
  store.notify(error instanceof Error ? error.message : 'The request could not be completed.', 'error')
}
