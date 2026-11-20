import { Outlet } from 'react-router-dom'
import { Navbar } from '../components/Navbar'
import './AppLayout.css'

export function AppLayout() {
  return (
    <div className="app-shell">
      <a className="skip-link" href="#main-content">Skip to content</a>
      <Navbar />
      <main id="main-content" className="app-content" tabIndex={-1}>
        <Outlet />
      </main>
      <footer className="app-footer">
        <span>Group B</span>
        <span>Vulnerability control. Made simple.</span>
      </footer>
    </div>
  )
}
