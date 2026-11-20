import { useEffect, useState } from 'react'
import { useAuth } from '../auth/context'
import { ApiError } from '../api/client'
import { FindingForm } from '../components/FindingForm'
import { canCreateFinding, canViewFindings, createFinding, loadFindings, type FindingSummary } from '../findings/findings'
import './FindingsPage.css'

export function FindingsPage() {
  const { session } = useAuth()
  const role = session.user?.role
  const canView = session.status === 'authenticated' && canViewFindings(role)
  const [page, setPage] = useState(1)
  const [version, setVersion] = useState(0)
  const [findings, setFindings] = useState<FindingSummary[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [creating, setCreating] = useState(false)
  const [saved, setSaved] = useState(false)

  useEffect(() => {
    if (!canView) return
    const controller = new AbortController()
    loadFindings(page, AbortSignal.any([controller.signal, AbortSignal.timeout(10000)]))
      .then(items => {
        if (!controller.signal.aborted) {
          setFindings(items)
          setError('')
          setLoading(false)
        }
      })
      .catch((failure: unknown) => {
        if (controller.signal.aborted) return
        setError(failure instanceof ApiError && failure.status === 403
          ? 'You do not have permission to view findings, or your account is inactive.'
          : failure instanceof ApiError && failure.status === 401
            ? 'Your session has expired. Please sign in again.'
            : 'Could not load findings. Please try again.')
        setLoading(false)
      })
    return () => controller.abort()
  }, [page, version, canView, session.user?.id, role])

  function reload(nextPage = page) {
    setPage(nextPage)
    setLoading(true)
    setError('')
    setVersion(value => value + 1)
  }

  if (!canView) return <p role="alert">You do not have permission to view findings.</p>

  return (
    <section className="findings-page">
      <h1>Findings</h1>
      {canCreateFinding(role) && !creating && <button type="button" onClick={() => {
        setCreating(true)
        setSaved(false)
      }}>New finding</button>}
      {creating && canCreateFinding(role) && <section>
        <h2>New finding</h2>
        <p>All fields are required. Status starts as New and discovery date is today (UTC).</p>
        <FindingForm mode="internal" onSubmit={createFinding} onSuccess={() => {
          setCreating(false)
          setSaved(true)
          reload(1)
        }} />
        <button type="button" onClick={() => setCreating(false)}>Cancel</button>
      </section>}
      {saved && <p role="status">Finding created.</p>}
      {loading ? <p role="status">Loading findings...</p> : error ? <div role="alert">
        <p>{error}</p><button type="button" onClick={() => reload()}>Retry</button>
      </div> : <>
        {findings.length === 0 ? <p>No findings on this page.</p> :
          <div className="findings-table"><table>
            <thead><tr>
              <th scope="col">Title</th><th scope="col">Asset / component</th>
              <th scope="col">Severity</th><th scope="col">Discovered</th>
              <th scope="col">Status</th><th scope="col">Source</th>
            </tr></thead>
            <tbody>{findings.map(finding => <tr key={finding.id}>
              <td>{finding.title}</td><td>{finding.affectedAsset}</td>
              <td>{finding.severity}</td><td>{finding.discoveryDate}</td>
              <td>{finding.status}</td><td>{finding.source}</td>
            </tr>)}</tbody>
          </table></div>}
        <nav aria-label="Findings pages">
          <button type="button" disabled={page === 1} onClick={() => reload(page - 1)}>Previous</button>
          <span>Page {page}</span>
          <button type="button" disabled={findings.length < 50 || page >= 1000000}
            onClick={() => reload(page + 1)}>Next</button>
        </nav>
      </>}
    </section>
  )
}
