import { useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useAuth } from '../auth/context'
import { ApiError } from '../api/client'
import { FindingFilterBar } from '../components/FindingFilterBar'
import { FindingForm } from '../components/FindingForm'
import { Icon } from '../components/Icon'
import {
  canCreateFinding, canViewFindings, createFinding, filtersFromParams, filtersToParams, findingReference, hasFilters,
  isoToDay, loadFindingAssignees, loadFindings, pageFromParams,
  type FindingAssignee, type FindingFilters, type FindingSummary,
} from '../findings/findings'
import './FindingsPage.css'

export function FindingsPage() {
  const { session } = useAuth()
  const role = session.user?.role
  const canView = session.status === 'authenticated' && canViewFindings(role)
  const [searchParams, setSearchParams] = useSearchParams()
  const query = searchParams.toString()
  // Page and filters live in the URL, so a filtered view can be bookmarked, shared or reached with Back.
  const { page, filters } = useMemo(() => {
    const params = new URLSearchParams(query)
    return { page: pageFromParams(params), filters: filtersFromParams(params) }
  }, [query])
  const filtered = hasFilters(filters)
  const [assignees, setAssignees] = useState<FindingAssignee[]>([])
  const [version, setVersion] = useState(0)
  const [findings, setFindings] = useState<FindingSummary[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [creating, setCreating] = useState(false)
  const [saved, setSaved] = useState(false)

  useEffect(() => {
    if (!canView) return
    const controller = new AbortController()
    loadFindings(page, filters, AbortSignal.any([controller.signal, AbortSignal.timeout(10000)]))
      .then(items => {
        if (!controller.signal.aborted) {
          setFindings(items)
          setError('')
          setLoading(false)
        }
      })
      .catch((failure: unknown) => {
        if (controller.signal.aborted) return
        setError(failure instanceof ApiError && failure.status === 400
          ? 'Some filters are not valid. Clear them and try again.'
          : failure instanceof ApiError && failure.status === 403
          ? 'You do not have permission to view findings, or your account is inactive.'
          : failure instanceof ApiError && failure.status === 401
            ? 'Your session has expired. Please sign in again.'
            : 'Could not load findings. Please try again.')
        setLoading(false)
      })
    return () => controller.abort()
  }, [page, filters, version, canView, session.user?.id, role])

  useEffect(() => {
    if (!canView) return
    const controller = new AbortController()
    // Owner filter options. If this fails the filter still offers "Anyone" and "Unassigned".
    loadFindingAssignees(AbortSignal.any([controller.signal, AbortSignal.timeout(10000)]))
      .then(users => { if (!controller.signal.aborted) setAssignees(users) })
      .catch(() => {})
    return () => controller.abort()
  }, [canView, session.user?.id])

  function show(nextFilters: FindingFilters, nextPage = 1) {
    setSearchParams(filtersToParams(nextFilters, nextPage))
    setLoading(true)
    setError('')
    setVersion(value => value + 1)
  }

  function reload(nextPage = page) {
    show(filters, nextPage)
  }

  if (!canView) return <div className="notice notice-error" role="alert">
    <Icon name="lock" />You do not have permission to view findings.
  </div>

  return (
    <section className="findings-page">
      <header className="page-heading">
        <div>
          <p className="eyebrow">Workspace / Vulnerability register</p>
          <h1>Findings</h1>
          <p>A clear view of reported vulnerabilities, ready for your next action.</p>
        </div>
        {canCreateFinding(role) && !creating && <button className="button-primary" type="button" onClick={() => {
          setCreating(true)
          setSaved(false)
        }}><Icon name="plus" />New finding</button>}
      </header>
      {creating && canCreateFinding(role) && <section className="panel finding-create">
        <div className="finding-create-heading">
          <div>
            <p className="eyebrow">Internal submission</p>
            <h2>New finding</h2>
            <p>Start with the details. New findings are dated today (UTC) with status New.</p>
          </div>
          <button type="button" onClick={() => setCreating(false)}>Cancel</button>
        </div>
        <FindingForm mode="internal" onSubmit={createFinding} onSuccess={() => {
          setCreating(false)
          setSaved(true)
          reload(1)
        }} />
      </section>}
      {saved && <p className="notice notice-success" role="status"><Icon name="check" />Finding created.</p>}
      <section className="panel findings-register" aria-label="Findings register">
      <div className="register-heading">
        <div><Icon name="shield" /><h2>Vulnerability register</h2></div>
        {!loading && !error && <span>{findings.length} {filtered ? 'matching ' : ''}on this page</span>}
      </div>
      <FindingFilterBar key={query} filters={filters} assignees={assignees} disabled={loading}
        onChange={nextFilters => show(nextFilters)} />
      {loading ? <p className="empty-state" role="status">Loading findings...</p> : error ? <div className="notice notice-error register-error" role="alert">
        <p>{error}</p>
        {filtered && <button type="button" onClick={() => show({})}>Clear filters</button>}
        <button type="button" onClick={() => reload()}>Retry</button>
      </div> : <>
        {findings.length === 0 ? <div className="empty-state">
          <Icon name="shield" size={36} />
          <h2>{filtered ? 'No findings match these filters' : 'No findings on this page'}</h2>
          <p>{filtered ? 'Try fewer or broader filters.'
            : page === 1 ? 'New submissions will appear here. Keep track of each finding as it moves through review.'
              : 'Go back to the previous page to see earlier findings.'}</p>
          {filtered && <button type="button" onClick={() => show({})}>Clear filters</button>}
        </div> :
          <div className="findings-table" role="region" aria-label="Findings table" tabIndex={0}><table>
            <caption className="sr-only">
              {filtered ? 'Findings matching the filters, newest first' : 'Reported vulnerabilities, newest first'}
            </caption>
            <thead><tr>
              <th scope="col">Title</th><th scope="col">Asset / component</th>
              <th scope="col">Severity</th><th scope="col">Discovered</th>
              <th scope="col">Status</th><th scope="col">Assignee</th>
              <th scope="col">Due</th><th scope="col">Source</th>
            </tr></thead>
            <tbody>{findings.map(finding => <tr key={finding.id}>
              <td><span className="finding-reference">{findingReference(finding.id)}</span>
                <Link className="finding-title" to={`/findings/${finding.id}`}>{finding.title}</Link></td>
              <td className="finding-asset">{finding.affectedAsset}</td>
              <td><span className={`badge badge-${finding.severity}`}>{finding.severity}</span></td>
              <td className="finding-date">{finding.discoveryDate}</td>
              <td><span className="badge badge-status">{finding.status?.replaceAll('_', ' ')}</span></td>
              <td className="finding-assignee">{finding.assignedToName ?? <span className="muted">Unassigned</span>}</td>
              <td className="finding-date">{finding.dueAt ? <>
                <time dateTime={finding.dueAt}>{isoToDay(finding.dueAt)}</time>
                {finding.isOverdue && <span className="badge badge-overdue">Overdue</span>}
              </> : <span className="muted">None</span>}</td>
              <td><span className="finding-source">{finding.source}</span></td>
            </tr>)}</tbody>
          </table></div>}
        <nav className="findings-pagination" aria-label="Findings pages">
          <button type="button" disabled={page === 1} onClick={() => reload(page - 1)}>Previous</button>
          <span>Page {page}</span>
          <button type="button" disabled={findings.length < 50 || page >= 1000000}
            onClick={() => reload(page + 1)}>Next</button>
        </nav>
      </>}
      </section>
    </section>
  )
}
