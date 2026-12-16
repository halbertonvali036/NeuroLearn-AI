import { create } from 'zustand'
import { authorized, HttpProblem, http } from '../../services/http'
import { hasAdministrativeRole } from '../../services/roles'
import { adminApi } from './api'
import type { AdminContext } from './types'

export type AdminAccount = { userId: string; displayName: string; roles: string[] }
export type AdminSession = 'loading' | 'signedOut' | 'denied' | 'signedIn' | 'error'

interface AdminAuthState {
  session: AdminSession
  account?: AdminAccount
  context?: AdminContext
  error?: string
  restore: () => Promise<void>
  signOut: () => Promise<void>
  refreshContext: () => Promise<void>
}

/**
 * The administration portal has no login form of its own. It restores the same
 * server session as the student workspace and only exposes its interface when
 * the API account carries an administrative role.
 */
export const useAdminAuth = create<AdminAuthState>((set, get) => ({
  session: 'loading',
  async restore() {
    set({ session: 'loading', error: undefined })
    try {
      // Validate the freshly issued access token directly. A reload still needs a cookie refresh.
      const account = await authorized<AdminAccount>('/auth/me')
      await accept(set, account)
    } catch (error) {
      if (error instanceof HttpProblem && error.status === 401) {
        set({ session: 'signedOut', account: undefined, context: undefined, error: undefined })
        return
      }
      // A non-administrator is indistinguishable from an anonymous visitor:
      // the route renders the ordinary 404 page instead of an access notice.
      if (error instanceof HttpProblem && error.status === 403) {
        set({ session: 'denied', account: undefined, context: undefined, error: undefined })
        return
      }
      set({ session: 'error', error: error instanceof Error ? error.message : 'The page could not be restored.' })
    }
  },
  async signOut() {
    await http.logout().catch(() => undefined)
    set({ session: 'signedOut', account: undefined, context: undefined, error: undefined })
  },
  async refreshContext() {
    if (get().session !== 'signedIn') return
    set({ context: await adminApi.context() })
  },
}))

async function accept(set: (partial: Partial<AdminAuthState>) => void, account: AdminAccount) {
  if (!hasAdministrativeRole(account)) {
    set({ session: 'denied', account: undefined, context: undefined, error: undefined })
    return
  }
  try {
    const context = await adminApi.context()
    set({ session: 'signedIn', account, context, error: undefined })
  } catch (error) {
    // The role claim and the API policy disagree: trust the API and hide the portal.
    if (error instanceof HttpProblem && (error.status === 401 || error.status === 403)) {
      set({ session: 'denied', account: undefined, context: undefined, error: undefined })
      return
    }
    throw error
  }
}
