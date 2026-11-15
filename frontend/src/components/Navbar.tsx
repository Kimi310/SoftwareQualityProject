import { NavLink } from 'react-router-dom'
import './Navbar.css'
import { useAuth } from '../auth/context'
import { SignOutButton } from '../auth/SignOutButton'

const links = [
  { to: '/', label: 'Dashboard' },
  { to: '/findings', label: 'Findings' },
  { to: '/reporting', label: 'Reporting' },
]

export function Navbar() {
  const { session } = useAuth()
  return (
    <header className="navbar">
      <span className="navbar-brand">SEA &amp; Students</span>
      <nav className="navbar-links">
        {links.map((l) => (
          <NavLink
            key={l.to}
            to={l.to}
            end={l.to === '/'}
            className={({ isActive }) => (isActive ? 'active' : undefined)}
          >
            {l.label}
          </NavLink>
        ))}
        {session.status === 'authenticated' && <span>{session.user.displayName}</span>}
        {session.status === 'authenticated' || session.status === 'error'
          ? <SignOutButton />
          : <NavLink to="/login">Sign in</NavLink>}
      </nav>
    </header>
  )
}
