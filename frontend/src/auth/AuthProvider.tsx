import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { AuthContext, type SessionState } from './context'
import { loadSession } from './session'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<SessionState>({ status: 'loading', user: null, error: null })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const timeout = setTimeout(() => controller.abort(new Error('Session check timed out.')), 10000)
    let active = true
    loadSession(controller.signal).then(user => {
      if (active) setSession(user
        ? { status: 'authenticated', user, error: null }
        : { status: 'anonymous', user: null, error: null })
    }).catch((error: unknown) => {
      if (active) setSession({
        status: 'error', user: null,
        error: error instanceof Error ? error.message : 'Unable to check your session.',
      })
    }).finally(() => clearTimeout(timeout))
    return () => {
      active = false
      clearTimeout(timeout)
      controller.abort()
    }
  }, [attempt])

  const refresh = useCallback(() => {
    setSession(current => current.status === 'anonymous' ? current : { status: 'loading', user: null, error: null })
    setAttempt(value => value + 1)
  }, [])

  useEffect(() => {
    window.addEventListener('focus', refresh)
    return () => window.removeEventListener('focus', refresh)
  }, [refresh])

  return <AuthContext.Provider value={{ session, refresh }}>{children}</AuthContext.Provider>
}
