import { useNavigate } from 'react-router-dom';
import './LoginPage.css'

export function LoginPage() {
  const navigate = useNavigate();
  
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
            <form className="login-form" onSubmit={(e) => {
              e.preventDefault()
              //just until real auth is setup
              navigate('/')
            }}>
              <div className="form-group">
                <label htmlFor="email">Email</label>
                <input
                  type="email"
                  id="email"
                  name="email"
                  placeholder="you@example.com"
                  autoComplete="email"
                />
              </div>
              <div className="form-group">
                <label htmlFor="password">Password</label>
                <input
                  type="password"
                  id="password"
                  name="password"
                  placeholder="••••••••"
                  autoComplete="current-password"
                />
              </div>
              <div className="form-options">
                <label className="checkbox-wrapper">
                  <input type="checkbox" name="remember" />
                  <span>Remember me</span>
                </label>
                
                <a href="#" className="forgot-link">Forgot password?</a>
                {/* replace above later with <Link to="/forgot-password"> */}
              </div>
              <button type="submit" className="submit-btn">Sign In</button>
            </form>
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
