import { create } from 'zustand'
import { HttpProblem, http } from '../../services/http'
import { adminApi } from './api'
import type { AdminContext } from './types'

export type AdminAccount = { userId: string; displayName: string; roles: string[] }
export type AdminSession = 'loading' | 'signedOut' | 'denied' | 'signedIn' | 'error'

export const isAdminAccount = (account: Pick<AdminAccount, 'roles'>) =>
  account.roles.includes('Administrator') || account.roles.includes('SuperAdmin')

interface AdminAuthState {
  session: AdminSession
  account?: AdminAccount
  context?: AdminContext
  error?: string
  restore: () => Promise<void>
  signIn: (email: string, password: string) => Promise<void>
  signOut: () => Promise<void>
  refreshContext: () => Promise<void>
}

export const useAdminAuth = create<AdminAuthState>((set, get) => ({
  session: 'loading',
  async restore() {
    set({ session: 'loading', error: undefined })
    try {
      const account = await http.restore()
      await accept(set, account)
    } catch (error) {
      if (error instanceof HttpProblem && error.status === 401) {
        set({ session: 'signedOut', account: undefined, context: undefined, error: undefined })
        return
      }
      set({ session: 'error', error: error instanceof Error ? error.message : 'The administration session could not be restored.' })
    }
  },
  async signIn(email, password) {
    set({ error: undefined })
    const account = await http.login(email, password)
    if (!isAdminAccount(account)) {
      await http.logout().catch(() => undefined)
      throw new Error('This account does not have administrative access.')
    }
    await accept(set, account)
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
  if (!isAdminAccount(account)) {
    set({ session: 'denied', account, context: undefined })
    return
  }
  const context = await adminApi.context()
  set({ session: 'signedIn', account, context, error: undefined })
}
