import { useEffect, useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { ApiError } from '../api/client'
import { useAuth } from '../auth/context'
import { FindingAttachments } from '../components/FindingAttachments'
import { Icon } from '../components/Icon'
import { canUploadAttachment } from '../findings/attachments'
import {
  canAssignFinding, canViewFindings, earliestDueDay, findingReference, getFinding, isoToDay, loadAssignableUsers,
  updateAssignment, type AssignableUser, type FindingDetail,
} from '../findings/findings'
import { saveErrors, type AssignmentErrors as FormErrors } from '../findings/assignmentErrors'
import './FindingDetailPage.css'

export function FindingDetailPage() {
  const { id } = useParams()
  const findingId = Number(id)
  const validId = Number.isInteger(findingId) && findingId > 0
  const { session } = useAuth()
  const role = session.user?.role
  const canView = session.status === 'authenticated' && canViewFindings(role)
  const canAssign = canView && canAssignFinding(role)
  const canUpload = canView && canUploadAttachment(role)
  const [finding, setFinding] = useState<FindingDetail | null>(null)
  const [users, setUsers] = useState<AssignableUser[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [reloadKey, setReloadKey] = useState(0)
  const [saved, setSaved] = useState(false)

  useEffect(() => {
    if (!canView || !validId) return
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(10000)])
    Promise.all([getFinding(findingId, signal), canAssign ? loadAssignableUsers(signal) : Promise.resolve([])])
      .then(([loaded, assignable]) => {
        if (controller.signal.aborted) return
        setFinding(loaded)
        setUsers(assignable)
        setError('')
        setLoading(false)
      })
      .catch((failure: unknown) => {
        if (controller.signal.aborted) return
        setError(loadErrorMessage(failure))
        setLoading(false)
      })
    return () => controller.abort()
  }, [findingId, validId, canView, canAssign, reloadKey, session.user?.id])

  function reload() {
    setLoading(true)
    setError('')
    setSaved(false)
    setReloadKey(value => value + 1)
  }

  if (!canView) return <div className="notice notice-error" role="alert">
    <Icon name="lock" />You do not have permission to view findings.
  </div>

  return <section className="finding-detail-page">
    <Link className="back-link" to="/findings">&larr; Back to findings</Link>
    {!validId ? <div className="notice notice-error" role="alert"><p>This finding does not exist.</p></div>
      : loading ? <p className="empty-state" role="status">Loading finding...</p>
        : error || !finding ? <div className="notice notice-error" role="alert">
          <p>{error || 'Could not load this finding.'}</p><button type="button" onClick={reload}>Retry</button>
        </div>
          : <>
            <FindingDetailView finding={finding} users={users} canAssign={canAssign} saved={saved}
              onSaved={updated => {
                setFinding(updated)
                setSaved(true)
              }}
              onReload={reload} />
            <FindingAttachments findingId={findingId} canUpload={canUpload} />
          </>}
  </section>
}

function loadErrorMessage(failure: unknown) {
  if (failure instanceof ApiError) {
    if (failure.status === 404) return 'This finding does not exist.'
    if (failure.status === 403) return 'You do not have permission to view this finding, or your account is inactive.'
    if (failure.status === 401) return 'Your session has expired. Please sign in again.'
  }
  return 'Could not load this finding. Please try again.'
}

type DetailProps = {
  finding: FindingDetail
  users: AssignableUser[]
  canAssign: boolean
  saved?: boolean
  onSaved: (finding: FindingDetail) => void
  onReload: () => void
}

export function FindingDetailView({ finding, users, canAssign, saved = false, onSaved, onReload }: DetailProps) {
  return <>
    <header className="page-heading">
      <div>
        <p className="eyebrow">{findingReference(finding.id)}</p>
        <h1>{finding.title}</h1>
        <p className="finding-detail-badges">
          <span className={`badge badge-${finding.severity}`}>{finding.severity}</span>
          <span className="badge badge-status">{finding.status}</span>
          {finding.isOverdue && <span className="badge badge-overdue">Overdue</span>}
        </p>
      </div>
    </header>
    {saved && <p className="notice notice-success" role="status"><Icon name="check" />Assignment saved.</p>}
    <div className="finding-detail-grid">
      <section className="panel finding-detail-body" aria-label="Finding details">
        <dl className="finding-facts">
          <div><dt>Asset / component</dt><dd>{finding.affectedAsset}</dd></div>
          <div><dt>Discovered</dt><dd>{finding.discoveryDate}</dd></div>
          <div><dt>Source</dt><dd className="capitalize">{finding.source}</dd></div>
        </dl>
        <h2>Description</h2>
        <p className="finding-description">{finding.description}</p>
      </section>
      <section className="panel finding-ownership" aria-label="Ownership">
        <h2>Ownership</h2>
        {canAssign
          ? <AssignmentForm key={finding.version} finding={finding} users={users} onSaved={onSaved} onReload={onReload} />
          : <dl className="finding-facts">
            <div><dt>Assignee</dt><dd>{finding.assignedToName ?? 'Unassigned'}</dd></div>
            <div><dt>Due</dt><dd>{finding.dueAt ? isoToDay(finding.dueAt) : 'No due date'}</dd></div>
          </dl>}
      </section>
    </div>
  </>
}

function AssignmentForm({ finding, users, onSaved, onReload }: Omit<DetailProps, 'canAssign' | 'saved'>) {
  const currentAssignee = finding.assignedToUserId ? String(finding.assignedToUserId) : ''
  const currentDueDay = isoToDay(finding.dueAt)
  const [assignee, setAssignee] = useState(currentAssignee)
  const [dueDay, setDueDay] = useState(currentDueDay)
  const [saving, setSaving] = useState(false)
  const [errors, setErrors] = useState<FormErrors>({})
  const assigneeListed = users.some(user => String(user.id) === currentAssignee)
  const changed = assignee !== currentAssignee || dueDay !== currentDueDay

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!changed) return setErrors({ form: 'Change the assignee or the due date first.' })
    setSaving(true)
    setErrors({})
    try {
      onSaved(await updateAssignment(finding.id!, {
        assignedToUserId: assignee !== currentAssignee ? Number(assignee) : undefined,
        dueDay: dueDay !== currentDueDay ? dueDay : undefined,
        version: finding.version!,
      }))
    } catch (failure) {
      setErrors(saveErrors(failure))
      setSaving(false)
    }
  }

  return <form className="assignment-form" onSubmit={submit} noValidate>
    <label htmlFor="assignee">Assignee</label>
    <select id="assignee" value={assignee} disabled={saving} aria-invalid={!!errors.assignee}
      aria-describedby={errors.assignee ? 'assignee-error' : undefined}
      onChange={event => setAssignee(event.target.value)}>
      {!currentAssignee && <option value="" disabled>Unassigned</option>}
      {currentAssignee && !assigneeListed &&
        <option value={currentAssignee} disabled>{finding.assignedToName ?? 'Current assignee'} (no longer assignable)</option>}
      {users.map(user => <option key={user.id} value={String(user.id)}>{user.displayName} ({user.role})</option>)}
    </select>
    {errors.assignee && <p className="field-error" id="assignee-error">{errors.assignee}</p>}

    <label htmlFor="due-date">Due date</label>
    <input id="due-date" type="date" value={dueDay} min={earliestDueDay(finding.discoveryDate)} disabled={saving}
      aria-invalid={!!errors.dueAt} aria-describedby={errors.dueAt ? 'due-date-error' : 'due-date-hint'}
      onChange={event => setDueDay(event.target.value)} />
    {errors.dueAt
      ? <p className="field-error" id="due-date-error">{errors.dueAt}</p>
      : <p className="field-hint" id="due-date-hint">Due by the end of the chosen day, your local time.</p>}

    {errors.form && <div className="notice notice-error" role="alert">
      <p>{errors.form}</p>
      {errors.conflict && <button type="button" onClick={onReload}>Reload</button>}
    </div>}
    <button className="button-primary" type="submit" disabled={saving || !changed}>
      {saving ? 'Saving...' : 'Save assignment'}
    </button>
  </form>
}
