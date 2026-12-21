import { Link, NavLink } from 'react-router-dom'
import './Navbar.css'
import { canReadAuditTrail } from '../audit/permissions'
import { useAuth } from '../auth/context'
import { SignOutButton } from '../auth/SignOutButton'
import { canViewFindings } from '../findings/findings'
import { Icon } from './Icon'

const internalLinks = [
  { to: '/', label: 'Dashboard', icon: 'dashboard' },
  { to: '/findings', label: 'Findings', icon: 'shield' },
] as const

const reportingLink = { to: '/reporting', label: 'Reporting', icon: 'report' } as const
const auditLink = { to: '/audit', label: 'Audit trail', icon: 'history' } as const

export function Navbar() {
  const { session } = useAuth()
  const visibleLinks = []
  if (session.status === 'anonymous') visibleLinks.push(reportingLink)
  if (canViewFindings(session.user?.role)) visibleLinks.push(...internalLinks)
  if (canReadAuditTrail(session.user?.role)) visibleLinks.push(auditLink)
  const displayName = session.user?.displayName || session.user?.username || 'User'
  const initials = displayName.trim().split(/\s+/).slice(0, 2).map(name => name[0]).join('')
  return (
    <header className="navbar">
      <div className="navbar-inner">
        <Link to="/" className="navbar-brand" aria-label="Vulnerability Control home">
          <span className="navbar-mark" aria-hidden="true">V</span>
          <span><strong>Vulnerability<span>Control</span></strong><small>Group B</small></span>
        </Link>
        {visibleLinks.length > 0 && <nav className="navbar-links" aria-label="Main navigation">
          {visibleLinks.map((link) => (
            <NavLink
              key={link.to}
              to={link.to}
              end={link.to === '/'}
              className={({ isActive }) => (isActive ? 'active' : undefined)}
            >
              <Icon name={link.icon} />{link.label}
            </NavLink>
          ))}
        </nav>}
        <div className="navbar-account">
          {session.status === 'authenticated' && <div className="navbar-user">
            <span className="navbar-avatar" aria-hidden="true">{initials}</span>
            <span className="navbar-identity"><strong title={displayName}>{displayName}</strong>
              <small>{session.user.role === 'pm' ? 'Project manager' : session.user.role}</small>
            </span>
          </div>}
          {session.status === 'authenticated' || session.status === 'error'
            ? <SignOutButton />
            : session.status === 'loading' ? <span className="navbar-session">Checking session...</span>
              : <Link className="button" to="/login">Sign in <Icon name="arrow" size={15} /></Link>}
        </div>
      </div>
    </header>
  )
}
