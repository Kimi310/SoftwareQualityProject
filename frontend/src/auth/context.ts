import { createContext, useContext } from 'react'
import type { CurrentUser } from './session'

export type SessionState =
  | { status: 'loading'; user: null; error: null }
  | { status: 'anonymous'; user: null; error: null }
  | { status: 'authenticated'; user: CurrentUser; error: null }
  | { status: 'error'; user: null; error: string }

export const AuthContext = createContext<{
  session: SessionState
  refresh: () => void
} | null>(null)

export function useAuth() {
  const auth = useContext(AuthContext)
  if (!auth) throw new Error('Authentication must be used inside AuthProvider.')
  return auth
}
