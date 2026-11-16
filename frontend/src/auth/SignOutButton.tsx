import { useState } from 'react'
import { ApiError } from '../api/client'
import { useAuth } from './context'
import { signOut } from './session'

export function SignOutButton() {
  const { refresh } = useAuth()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function logout() {
    setBusy(true)
    setError(null)
    try {
      await signOut()
    } catch (failure) {
      if (failure instanceof ApiError && failure.status === 401) {
        refresh()
      } else {
        setError(failure instanceof Error ? failure.message : 'Sign-out failed. Please try again.')
      }
      setBusy(false)
    }
  }

  return <>
    <button type="button" onClick={logout} disabled={busy}>
      {busy ? 'Signing out...' : 'Sign out'}
    </button>
    {error && <span role="alert">{error}</span>}
  </>
}
