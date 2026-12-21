import { Navigate, Outlet } from 'react-router-dom'
import { useAuth } from './context'
import { SignOutButton } from './SignOutButton'

export function SessionRoute({ access }: { access: 'authenticated' | 'anonymous' }) {
  const { session, refresh } = useAuth()
  if (session.status === 'loading') return <p role="status">Checking your session...</p>
  if (session.status === 'error') return <div>
    <p role="alert">{session.error}</p>
    <button type="button" onClick={refresh}>Retry</button>
    <SignOutButton />
  </div>
  if (session.status !== access) return <Navigate to={session.status === 'anonymous' ? '/login' : '/'} replace />
  return <Outlet key={session.user && `${session.user.id}:${session.user.role}`} />
}
