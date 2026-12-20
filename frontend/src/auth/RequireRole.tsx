import { Outlet } from 'react-router-dom'
import { NotFoundPage } from '../pages/NotFoundPage'
import { useAuth } from './context'

/**
 * Renders the child route only for a signed-in user whose role passes `allowed`. Anyone else gets the ordinary
 * "Page not found", so the page's existence isn't advertised, and the child is never rendered: a lazily loaded page
 * isn't even downloaded, and it sends no requests. Use it inside RequireAuth. The API still enforces the same rule.
 */
export function RequireRole({ allowed }: { allowed: (role?: string | null) => boolean }) {
  const { session } = useAuth()
  if (session.status !== 'authenticated' || !allowed(session.user.role)) return <NotFoundPage />
  return <Outlet />
}
