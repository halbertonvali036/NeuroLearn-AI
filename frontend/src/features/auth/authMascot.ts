import { createContext, useContext, useLayoutEffect } from 'react'
import type { MascotState } from '../../components/Mascot'

export const AuthMascotContext = createContext<(state: MascotState) => void>(() => undefined)

export function useAuthMascot(state: MascotState) {
  const report = useContext(AuthMascotContext)
  useLayoutEffect(() => { report(state) }, [report, state])
}
