import { Link } from 'react-router-dom'
import { Icon } from '../components/Icon'
import { useAuth } from '../auth/context'
import { canViewFindings } from '../findings/findings'

export function DashboardPage() {
  const { session } = useAuth()
  const canView = canViewFindings(session.user?.role)
  return (
    <section>
      <header className="page-heading">
        <div>
          <p className="eyebrow">Workspace / Overview</p>
          <h1>Dashboard</h1>
          <p>A focused workspace for finding, reporting, and tracking vulnerabilities.</p>
        </div>
      </header>
      <div className="panel dashboard-intro">
        <p className="eyebrow">Vulnerability control. Made simple.</p>
        <h2>Less noise. More clarity.</h2>
        <p>Bring reports together, understand what is affected, and keep the next step in sight.</p>
        {canView ? <Link className="button button-primary" to="/findings">
          Open findings <Icon name="arrow" size={16} />
        </Link> : <p className="notice">Your account is awaiting an application role. Contact your administrator for access to findings.</p>}
      </div>
      <div className="workspace-cards">
        <article className="panel workspace-card">
          <Icon name="shield" size={26} />
          <h2>Your finding register</h2>
          <p>See reported vulnerabilities with their affected components, severity, and current status.</p>
          {canView && <Link to="/findings">View findings <Icon name="arrow" size={15} /></Link>}
        </article>
        <article className="panel workspace-card">
          <Icon name="report" size={26} />
          <h2>See something? Report it.</h2>
          <p>Share a vulnerability through the public reporting form. No account is needed to submit a report.</p>
          <Link to="/reporting">Report a vulnerability <Icon name="arrow" size={15} /></Link>
        </article>
      </div>
    </section>
  )
}
