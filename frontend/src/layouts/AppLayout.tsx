import { Outlet } from 'react-router-dom'
import { Navbar } from '../components/Navbar'
import './AppLayout.css'

export function AppLayout() {
  return (
    <div className="app-shell">
      <Navbar />
      <main className="app-content">
        <Outlet />
      </main>
    </div>
  )
}
