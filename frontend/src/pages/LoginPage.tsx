import { Link, Navigate } from 'react-router-dom'
import { useAuth } from '../auth/context'
import { authUrl } from '../auth/session'
import { SignOutButton } from '../auth/SignOutButton'
import './LoginPage.css'

export function LoginPage() {
  const { session, refresh } = useAuth()
  if (session.status === 'authenticated') return <Navigate to="/" replace />
  
  return (
    <>
      <div className="login-page">
        <div className="logo" aria-label="SEA & Students">
          <span className="logo-mark">V</span>
          <div className="logo-text">
            <span className="logo-text-line">SEA &</span>
            <span className="logo-text-line">Students</span>
          </div>
        </div>
        <main className="login-content">
          <header className="login-header">
            <span className="header-left">Vulnerability</span>
            <span className="header-right">Control</span>
          </header>
          <div className="login-frame">
            <div className="login-form">
              <p>Your password is entered securely on Keycloak's login page, not in this app.</p>
              {session.status === 'loading' && <p role="status">Checking your session...</p>}
              {session.status === 'error' && <>
                <p role="alert">{session.error}</p>
                <button type="button" onClick={refresh}>Retry session check</button>
                <SignOutButton />
              </>}
              <a href={authUrl('/auth/login')} className="submit-btn">Sign in with Keycloak</a>
              <Link to="/reporting">Report a vulnerability without signing in</Link>
            </div>
          </div>
          <footer className="login-footer">
            <span className="footer-left">Made</span>
            <span className="footer-right">Simple</span>
          </footer>
        </main>
      </div>
    </>
  )
}
