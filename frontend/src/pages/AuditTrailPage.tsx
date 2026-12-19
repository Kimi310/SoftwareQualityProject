import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { ApiError } from '../api/client'
import {
  auditActions, auditFiltersFromParams, auditFiltersToParams, auditPageSize, describeActor, describeEvent,
  hasAuditFilters, isAuditAction, loadAuditEvents, parseFindingReference, verifyAuditTrail,
  type AuditEvent, type AuditFilters, type AuditIntegrity, type EventPart,
} from '../audit/auditTrail'
import { useAuth } from '../auth/context'
import { Icon } from '../components/Icon'
import { formatBytes, shortHash } from '../findings/attachments'
import { findingReference, maxPage, pageFromParams } from '../findings/findings'
import './AuditTrailPage.css'
import './FindingsPage.css'

function loadErrorMessage(failure: unknown) {
  const status = failure instanceof ApiError ? failure.status : undefined
  switch (status) {
    case 400: return 'Some filters are not valid. Clear them and try again.'
    case 401: return 'Your session has expired. Please sign in again.'
    case 403: return 'You do not have permission to read the audit trail, or your account is inactive.'
    default: return 'Could not load the audit trail. Please try again.'
  }
}

/** AUDIT-02: the audit trail, for PMs and auditors. Reached only through RequireRole in the router. */
export default function AuditTrailPage() {
  const { session } = useAuth()
  const role = session.user?.role
  const [searchParams, setSearchParams] = useSearchParams()
  const query = searchParams.toString()
  const { page, filters } = useMemo(() => {
    const params = new URLSearchParams(query)
    return { page: pageFromParams(params), filters: auditFiltersFromParams(params) }
  }, [query])
  const filtered = hasAuditFilters(filters)
  const [events, setEvents] = useState<AuditEvent[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [version, setVersion] = useState(0)

  // Reloads when the URL (page/filters) changes, on Retry (version) and when the signed-in user or role changes.
  useEffect(() => {
    const controller = new AbortController()
    loadAuditEvents(role, page, filters, AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]))
      .then(items => {
        if (controller.signal.aborted) return
        setEvents(items)
        setError('')
        setLoading(false)
      })
      .catch((failure: unknown) => {
        if (controller.signal.aborted) return
        setError(loadErrorMessage(failure))
        setLoading(false)
      })
    return () => controller.abort()
  }, [page, filters, version, role, session.user?.id])

  function show(nextFilters: AuditFilters, nextPage = 1) {
    setSearchParams(auditFiltersToParams(nextFilters, nextPage))
    setLoading(true)
    setError('')
    setVersion(value => value + 1)
  }

  return <section className="findings-page audit-page">
    <header className="page-heading">
      <div>
        <p className="eyebrow">Workspace / Audit trail</p>
        <h1>Audit trail</h1>
        <p>Who changed what, on which finding, and when. Events can't be edited or removed.</p>
      </div>
    </header>

    <IntegrityCheck role={role} />

    <section className="panel findings-register" aria-label="Audit events">
      <div className="register-heading">
        <div><Icon name="history" /><h2>Events</h2></div>
        {!loading && !error && <span>{events.length} {filtered ? 'matching ' : ''}on this page</span>}
      </div>
      <AuditFilterBar key={query} filters={filters} disabled={loading} onChange={next => show(next)} />
      {filters.actor !== undefined && <p className="audit-actor-filter">
        Showing events by {events.find(event => event.actorUserId === filters.actor)?.actorName
          ?? `user ${filters.actor}`}.{' '}
        <button type="button" className="button-quiet" onClick={() => show({ ...filters, actor: undefined })}>
          Show everyone
        </button>
      </p>}
      {eventsBody()}
    </section>
  </section>

  function eventsBody() {
    const clearButton = filtered && <button type="button" onClick={() => show({})}>Clear filters</button>
    if (loading) return <p className="empty-state" role="status">Loading audit events...</p>
    if (error) return <div className="notice notice-error register-error" role="alert">
      <p>{error}</p>
      {clearButton}
      <button type="button" onClick={() => show(filters, page)}>Retry</button>
    </div>

    // The API returns no total, so a full page is the only hint that there may be a next one.
    const mayHaveNextPage = events.length >= auditPageSize && page < maxPage
    return <>
      {events.length === 0
        ? <div className="empty-state">
          <Icon name="history" size={36} />
          <h2>{filtered ? 'No events match these filters' : 'No events on this page'}</h2>
          {clearButton}
        </div>
        : <AuditTable events={events} onActor={actor => show({ ...filters, actor })} />}
      <nav className="findings-pagination" aria-label="Audit trail pages">
        <button type="button" disabled={page === 1} onClick={() => show(filters, page - 1)}>Previous</button>
        <span>Page {page}</span>
        <button type="button" disabled={!mayHaveNextPage} onClick={() => show(filters, page + 1)}>Next</button>
      </nav>
    </>
  }
}

export function AuditTable({ events, onActor }: { events: AuditEvent[]; onActor: (userId: number) => void }) {
  return <div className="findings-table audit-table" role="region" aria-label="Audit events table" tabIndex={0}>
    <table>
      <caption className="sr-only">Audit events, newest first</caption>
      <thead><tr>
        <th scope="col">When</th><th scope="col">Finding</th><th scope="col">Action</th>
        <th scope="col">Who</th><th scope="col">What changed</th><th scope="col">Chain #</th>
      </tr></thead>
      <tbody>{events.map(event => <tr key={event.id}>
        <td className="finding-date">
          <time dateTime={event.occurredAt} title={event.occurredAt}>
            {event.occurredAt ? new Date(event.occurredAt).toLocaleString() : ''}
          </time>
        </td>
        <td>
          <span className="finding-reference">{findingReference(event.findingId)}</span>
          <Link className="finding-title" to={`/findings/${event.findingId}`}>{event.findingTitle}</Link>
        </td>
        <td><span className={`badge badge-status audit-action audit-${event.action}`}>
          {isAuditAction(event.action) ? auditActions[event.action] : event.action}
        </span></td>
        <td className="finding-assignee">
          {event.actorType === 'user' && event.actorUserId
            ? <button type="button" className="audit-actor" title="Show only this person's events"
              onClick={() => onActor(event.actorUserId!)}>{describeActor(event)}</button>
            : describeActor(event)}
        </td>
        <td><EventDetails parts={describeEvent(event)} /></td>
        <td className="audit-seq">{event.chainSeq}</td>
      </tr>)}</tbody>
    </table>
  </div>
}

function EventDetails({ parts }: { parts: EventPart[] }) {
  if (parts.length === 0) return <span className="muted">—</span>
  return <ul className="audit-details">{parts.map((part, index) => <li key={index}>{renderPart(part)}</li>)}</ul>
}

function FieldValue({ text }: { text: string | undefined }) {
  return text ? <strong>{text}</strong> : <span className="muted">none</span>
}

function renderPart(part: EventPart) {
  switch (part.kind) {
    case 'change':
      return <>{part.field}: <FieldValue text={part.from} /> → <FieldValue text={part.to} /></>
    case 'hashed':
      return <>{part.field} changed{' '}
        <code title={`Before: ${part.from ?? 'none'}\nAfter: ${part.to ?? 'none'}`}>
          {shortHash(part.from)} → {shortHash(part.to)}
        </code>
        <span className="muted"> (text not kept in the trail)</span>
      </>
    case 'reason':
      return <>Reason: <q>{part.text}</q></>
    case 'attachment':
      return <>{part.fileName}{part.sizeBytes !== undefined && <> ({formatBytes(part.sizeBytes)})</>}
        {part.sha256 && <> <code title={part.sha256}>{shortHash(part.sha256)}</code></>}</>
    case 'snapshot':
      return <>{part.title} · {part.severity} · {part.asset}</>
    case 'fields':
      return <>Changed directly in the database: {part.fields.join(', ')}</>
  }
}

function AuditFilterBar({ filters, disabled, onChange }: {
  filters: AuditFilters; disabled: boolean; onChange: (filters: AuditFilters) => void
}) {
  const [finding, setFinding] = useState(filters.finding ? findingReference(filters.finding) : '')
  const [action, setAction] = useState<string>(filters.action ?? '')
  const [from, setFrom] = useState(filters.from ?? '')
  const [to, setTo] = useState(filters.to ?? '')
  const [problem, setProblem] = useState('')
  const [findingInvalid, setFindingInvalid] = useState(false)

  function submit(event: FormEvent) {
    event.preventDefault()
    const findingId = finding.trim() ? parseFindingReference(finding) : undefined
    setFindingInvalid(finding.trim() !== '' && findingId === undefined)
    if (finding.trim() && findingId === undefined) return setProblem('Enter a finding number, such as FND-0044.')
    if (from && to && from > to) return setProblem('The start date must not be after the end date.')
    setProblem('')
    onChange({
      finding: findingId, action: isAuditAction(action) ? action : undefined, actor: filters.actor,
      from: from || undefined, to: to || undefined,
    })
  }

  return <form className="finding-filters audit-filters" onSubmit={submit} role="search" aria-label="Filter audit events">
    <label><span>Finding</span>
      <input type="search" value={finding} placeholder="FND-0044" maxLength={20} disabled={disabled}
        aria-invalid={findingInvalid} onChange={event => setFinding(event.target.value)} />
    </label>
    <label><span>Action</span>
      <select value={action} disabled={disabled} onChange={event => setAction(event.target.value)}>
        <option value="">Any action</option>
        {Object.entries(auditActions).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
      </select>
    </label>
    <label><span>From</span>
      <input type="date" value={from} max={to || undefined} disabled={disabled} onChange={event => setFrom(event.target.value)} />
    </label>
    <label><span>To</span>
      <input type="date" value={to} min={from || undefined} disabled={disabled} onChange={event => setTo(event.target.value)} />
    </label>
    <div className="filter-actions">
      <button type="submit" disabled={disabled}>Filter</button>
      <button type="button" className="button-quiet" disabled={disabled} onClick={() => onChange({})}>Clear</button>
    </div>
    {problem && <p className="field-error audit-filter-error" role="alert">{problem}</p>}
  </form>
}

/** Runs only when asked: it reads the whole trail. The result is not kept between visits. */
function IntegrityCheck({ role }: { role: string | null | undefined }) {
  const [state, setState] = useState<
    { status: 'idle' } | { status: 'checking' } | { status: 'done'; report: AuditIntegrity } | { status: 'failed' }
  >({ status: 'idle' })

  async function verify() {
    setState({ status: 'checking' })
    try {
      setState({ status: 'done', report: await verifyAuditTrail(role, AbortSignal.timeout(60000)) })
    } catch {
      setState({ status: 'failed' })
    }
  }

  return <section className="panel audit-integrity" aria-label="Integrity check">
    <div>
      <h2>Integrity</h2>
      <p>Recomputes the hash chain to show whether any event was changed or removed after it was written.</p>
    </div>
    <button type="button" onClick={verify} disabled={state.status === 'checking'}>
      {state.status === 'checking' ? 'Checking...' : 'Verify chain'}
    </button>
    {state.status === 'failed' && <p className="notice notice-error" role="alert">Could not check the chain. Please try again.</p>}
    {state.status === 'done' && (state.report.intact
      ? <p className="notice notice-success" role="status">
        <Icon name="check" />Intact: {state.report.eventCount} events, head <code title={state.report.headHash ?? ''}>
          {shortHash(state.report.headHash ?? '', 16)}</code>
      </p>
      : <p className="notice notice-error" role="alert">
        Broken at event #{state.report.firstBrokenSeq}: {state.report.problem}
      </p>)}
  </section>
}
