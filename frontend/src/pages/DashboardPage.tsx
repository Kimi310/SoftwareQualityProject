import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '../components/Icon'
import { useAuth } from '../auth/context'
import {
  canViewFindings, daysOverdue, findingReference, findingSeverities, findingStatuses, isoToDay, loadDashboardSummary,
  openFindingStatuses, type FindingSummaryStats,
} from '../findings/findings'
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

      {summary && <DashboardView summary={summary} />}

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

const overdueLink = '/findings?overdue=true'

function capitalize(text: string) {
  return text.charAt(0).toUpperCase() + text.slice(1)
}

/** The dashboard's figures. Every number comes straight from the API's summary, so totals match the data. */
export function DashboardView({ summary, now = new Date() }: { summary: FindingSummaryStats; now?: Date }) {
  const sla = summary.sla ?? { onTrack: 0, overdue: 0, noDueDate: 0, compliancePercent: null }
  const overdue = sla.overdue ?? 0
  const compliance = sla.compliancePercent ?? null
  const mostOverdue = summary.mostOverdue ?? []

  return <>
    <section className="panel sla-panel" aria-labelledby="sla-heading">
      <div className="sla-score">
        <h2 id="sla-heading">SLA compliance</h2>
        {compliance === null ? <>
          <p className="sla-figure sla-none">No due dates set</p>
          <p className="sla-caption">No open finding has a due date yet, so there is nothing to measure.</p>
        </> : <>
          <p className="sla-figure"><strong>{compliance}%</strong> on track</p>
          <div className="sla-bar" role="meter" aria-valuemin={0} aria-valuemax={100} aria-valuenow={compliance}
            aria-label={`${compliance}% of open findings with a due date are on track`}>
            <span style={{ width: `${compliance}%` }} />
          </div>
          <p className="sla-caption">
            {sla.onTrack} of {(sla.onTrack ?? 0) + overdue} open findings with a due date are on track.
          </p>
        </>}
      </div>
      <dl className="sla-counts">
        <div className="sla-count">
          <dt>On track</dt><dd>{sla.onTrack ?? 0}</dd>
        </div>
        <div className={`sla-count ${overdue > 0 ? 'sla-count-overdue' : ''}`}>
          <dt>Overdue</dt>
          <dd>{overdue > 0 ? <Link to={overdueLink} aria-label={`${overdue} overdue findings, view them`}>{overdue}</Link> : 0}</dd>
        </div>
        <div className="sla-count">
          <dt>No due date</dt><dd>{sla.noDueDate ?? 0}</dd>
        </div>
      </dl>
      <p className="sla-note">
        Counts open findings only. Remediated and accepted-risk findings are closed and never overdue.
      </p>
    </section>

    <section className="panel overdue-panel" aria-labelledby="overdue-heading">
      <div className="overdue-heading">
        <h2 id="overdue-heading">Overdue findings</h2>
        {overdue > 0 && <Link to={overdueLink}>View all overdue ({overdue}) <Icon name="arrow" size={15} /></Link>}
      </div>
      {mostOverdue.length === 0 ? <p className="overdue-empty"><Icon name="check" />Nothing is overdue.</p>
        : <table className="overdue-table">
          <caption className="sr-only">The longest overdue open findings</caption>
          <thead><tr>
            <th scope="col">Finding</th><th scope="col">Severity</th><th scope="col">Due</th>
            <th scope="col">Overdue by</th><th scope="col">Owner</th>
          </tr></thead>
          <tbody>{mostOverdue.map(finding => {
            const days = finding.dueAt ? daysOverdue(finding.dueAt, now) : 0
            return <tr key={finding.id}>
              <td><span className="finding-reference">{findingReference(finding.id)}</span>
                <Link to={`/findings/${finding.id}`}>{finding.title}</Link></td>
              <td><span className={`badge badge-${finding.severity}`}>{finding.severity}</span></td>
              <td><time dateTime={finding.dueAt}>{isoToDay(finding.dueAt)}</time></td>
              <td className="overdue-days">{days === 0 ? 'Less than a day' : days === 1 ? '1 day' : `${days} days`}</td>
              <td>{finding.assignedToName ?? <span className="muted">Unassigned</span>}</td>
            </tr>
          })}</tbody>
        </table>}
    </section>

    <h2 className="dashboard-subheading">Open findings by severity <span>({summary.totalOpen ?? 0} open)</span></h2>
    <div className="dashboard-summary">
      {findingSeverities.map(severity => {
        const late = summary.overdueBySeverity?.[severity] ?? 0
        return <article key={severity} className={`summary-card ${severity}`}>
          <p className="summary-value">{summary.bySeverity?.[severity] ?? 0}</p>
          <p className="summary-label">{capitalize(severity)}</p>
          {late > 0 && <p className="summary-overdue">{late} overdue</p>}
        </article>
      })}
    </div>

    <h2 className="dashboard-subheading">Open findings by status <span>({summary.totalOpen ?? 0} open)</span></h2>
    <StatusCards statuses={openFindingStatuses} counts={summary.byStatus} />

    <h2 className="dashboard-subheading">All findings by status <span>({summary.total ?? 0} in total)</span></h2>
    <StatusCards statuses={findingStatuses} counts={summary.allByStatus} />
  </>
}

function StatusCards({ statuses, counts }: { statuses: readonly string[]; counts: FindingSummaryStats['byStatus'] }) {
  return <div className="dashboard-summary">
    {statuses.map(status => <article key={status} className="summary-card">
      <p className="summary-value">{counts?.[status] ?? 0}</p>
      <p className="summary-label">{capitalize(status)}</p>
    </article>)}
  </div>
}
