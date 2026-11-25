import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '../components/Icon'
import { useAuth } from '../auth/context'
import { canViewFindings, loadDashboardSummary, type FindingSummaryStats } from '../findings/findings'
import './DashboardPage.css'

export function DashboardPage() {
  const { session } = useAuth()
  const canView = canViewFindings(session.user?.role)
  const [summary, setSummary] = useState<FindingSummaryStats | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  useEffect(() => {
      if (!canView) return
      const controller = new AbortController()
      loadDashboardSummary(AbortSignal.any([controller.signal, AbortSignal.timeout(10000)]))
        .then(data => {
          setSummary(data)
          setError('')
        })
      .catch((e: unknown) => {
        if (e instanceof DOMException && (e.name === 'AbortError' || e.name === 'CancellationError')) {
          return
        }
        setError(e instanceof Error ? e.message : 'Failed to load dashboard')
      })
      .finally(() => setLoading(false))
    return () => controller.abort()
  }, [canView, session.user?.id])

  if (!canView) return (
    <div className="notice notice-error" role="alert">
      <Icon name="lock" />You do not have permission to view findings.
    </div>
  )

  const severityOrder = ['critical', 'high', 'medium', 'low'] as const
  const statusOrder = ['new', 'triaged', 'in progress', 'remediated', 'accepted risk'] as const

  return (
    <section>
      <header className="page-heading">
        <div>
          <p className="eyebrow">Workspace / Overview</p>
          <h1>Dashboard</h1>
          <p>A focused workspace for finding, reporting, and tracking vulnerabilities.</p>
        </div>
      </header>

      {loading && !summary && (
        <div className="dashboard-skeleton" aria-busy="true">
          {[...Array(4)].map((_, i) => <div key={i} className="skeleton-card" />)}
          {[...Array(5)].map((_, i) => <div key={i} className="skeleton-card" />)}
          <div className="skeleton-card" />
        </div>
      )}

      {error && <div className="notice notice-error" role="alert">{error}</div>}

      {summary && (
        <div className="dashboard-summary">
          {severityOrder.map(sev => {
            const count = summary.bySeverity?.[sev] ?? 0
            return (
              <article key={sev} className={`summary-card ${sev}`}>
                <p className="summary-value">{count}</p>
                <p className="summary-label">{sev.charAt(0).toUpperCase() + sev.slice(1)}</p>
              </article>
            )
          })}
          {statusOrder.map(st => {
            const count = summary.byStatus?.[st] ?? 0
            return (
              <article key={st} className="summary-card">
                <p className="summary-value">{count}</p>
                <p className="summary-label">{st.charAt(0).toUpperCase() + st.slice(1)}</p>
              </article>
            )
          })}
          <article className={`summary-card ${(summary.overdueCount ?? 0) > 0 ? 'overdue' : ''}`}>
            <p className="summary-value">{summary.overdueCount ?? 0}</p>
            <p className="summary-label">Overdue (SLA)</p>
          </article>
        </div>
      )}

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
          <p>Share a vulnerability through the public reporting form.</p>
          <Link to="/reporting">Report a vulnerability <Icon name="arrow" size={15} /></Link>
        </article>
      </div>
    </section>
  )
}
