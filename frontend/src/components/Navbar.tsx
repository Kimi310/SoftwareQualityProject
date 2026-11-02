import { NavLink } from 'react-router-dom'
import './Navbar.css'

const links = [
  { to: '/', label: 'Dashboard' },
  { to: '/findings', label: 'Findings' },
  { to: '/reporting', label: 'Reporting' },
]

export function Navbar() {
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
        <NavLink to="/login">Sign out</NavLink>
      </nav>
    </header>
  )
}
