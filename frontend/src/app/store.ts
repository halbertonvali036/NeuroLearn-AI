import { create } from 'zustand'
import { createFixture } from '../data/fixtures'
import type { Workspace } from '../domain/models'
import { workspaceRepository } from '../services/mock'

type Notice = { message: string; kind: 'success' | 'error'; id: number }
interface AppStore {
  workspace: Workspace
  notice?: Notice
  update: (change: (current: Workspace) => Workspace) => void
  notify: (message: string, kind?: Notice['kind']) => void
  dismiss: () => void
  reset: () => void
}

export const useApp = create<AppStore>((set, get) => ({
  workspace: workspaceRepository.read(),
  update(change) {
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
    get().update(() => createFixture())
    if (get().notice?.kind !== 'error') get().notify('Demo workspace restored.')
  },
}))

export const useWorkspace = () => useApp((state) => state.workspace)
