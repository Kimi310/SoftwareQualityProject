import { useState, type FormEvent } from 'react'
import { changeErrors, type ChangeErrors } from '../findings/assignmentErrors'
import {
  findingSeverities, findingStatuses, maxReasonLength, statusNeedsReason, updateDetails, updateStatus,
  type DetailsChange, type FindingDetail,
} from '../findings/findings'
import { reportLimits } from '../reporting/submission'

type ChangeFormProps = {
  finding: FindingDetail
  onSaved: (finding: FindingDetail, notice: string) => void
  onReload: () => void
}

function FormError({ errors, onReload }: { errors: ChangeErrors; onReload: () => void }) {
  if (!errors.form) return null
  return <div className="notice notice-error" role="alert">
    <p>{errors.form}</p>
    {errors.conflict && <button type="button" onClick={onReload}>Reload</button>}
  </div>
}

function FieldError({ id, message }: { id: string; message?: string }) {
  return message ? <p className="field-error" id={id}>{message}</p> : null
}

/** FIND-06: change the status. Closing needs a reason; accepted risk is offered to PMs only. */
export function StatusForm({ finding, canAcceptRisk, onSaved, onReload }: ChangeFormProps & { canAcceptRisk: boolean }) {
  const current = finding.status ?? 'new'
  const [status, setStatus] = useState(current)
  const [reason, setReason] = useState('')
  const [saving, setSaving] = useState(false)
  const [errors, setErrors] = useState<ChangeErrors>({ fields: {} })
  const needsReason = statusNeedsReason(status)
  const options = findingStatuses.filter(option =>
    option !== 'accepted risk' || canAcceptRisk || current === 'accepted risk')

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (status === current) return setErrors({ fields: {}, form: 'Choose a different status first.' })
    if (needsReason && !reason.trim())
      return setErrors({ fields: { reason: 'Give a reason for closing this finding.' } })
    setSaving(true)
    setErrors({ fields: {} })
    try {
      const updated = await updateStatus(finding.id!, { status, reason, version: finding.version! })
      onSaved(updated, 'Status saved.')
    } catch (failure) {
      setErrors(changeErrors(failure, 'status'))
      setSaving(false)
    }
  }

  return <form className="assignment-form" onSubmit={submit} noValidate aria-label="Change status">
    <label htmlFor="status">Status</label>
    <select id="status" value={status} disabled={saving} aria-invalid={!!errors.fields.status}
      onChange={event => setStatus(event.target.value)}>
      {options.map(option => <option key={option} value={option}
        disabled={option === 'accepted risk' && !canAcceptRisk}>{option}</option>)}
    </select>
    <FieldError id="status-error" message={errors.fields.status} />

    {(needsReason || reason) && <>
      <label htmlFor="status-reason">Reason{needsReason ? '' : ' (optional)'}</label>
      <textarea id="status-reason" rows={3} value={reason} maxLength={maxReasonLength} disabled={saving}
        required={needsReason} aria-invalid={!!errors.fields.reason}
        aria-describedby={errors.fields.reason ? 'status-reason-error' : 'status-reason-hint'}
        onChange={event => setReason(event.target.value)} />
      {errors.fields.reason
        ? <FieldError id="status-reason-error" message={errors.fields.reason} />
        : <p className="field-hint" id="status-reason-hint">Kept in the audit trail.</p>}
    </>}

    <FormError errors={errors} onReload={onReload} />
    <button className="button-primary" type="submit" disabled={saving || status === current}>
      {saving ? 'Saving...' : 'Save status'}
    </button>
  </form>
}

/** FIND-06: edit title, severity, asset and description. Only the changed fields are sent. */
export function DetailsForm({ finding, onSaved, onReload, onCancel }: ChangeFormProps & { onCancel: () => void }) {
  const initial = {
    title: finding.title ?? '', severity: finding.severity ?? '',
    affectedAsset: finding.affectedAsset ?? '', description: finding.description ?? '',
  }
  const [values, setValues] = useState(initial)
  const [saving, setSaving] = useState(false)
  const [errors, setErrors] = useState<ChangeErrors>({ fields: {} })
  const set = (field: keyof typeof initial) =>
    (event: { target: { value: string } }) => setValues(previous => ({ ...previous, [field]: event.target.value }))

  function changes(): DetailsChange {
    const change: DetailsChange = { version: finding.version! }
    for (const field of ['title', 'severity', 'affectedAsset', 'description'] as const) {
      const value = field === 'severity' ? values[field] : values[field].trim()
      if (value !== initial[field]) change[field] = value
    }
    return change
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    // Error keys are lower case to match the keys changeErrors gives API validation errors ("affectedasset").
    const fields: Record<string, string> = {}
    for (const field of ['title', 'affectedAsset', 'description'] as const)
      if (!values[field].trim()) fields[field.toLowerCase()] = 'This field is required.'
    if (Object.keys(fields).length) return setErrors({ fields })
    const change = changes()
    const editedFields = Object.keys(change).filter(key => key !== 'version')
    if (editedFields.length === 0) return setErrors({ fields: {}, form: 'Change at least one field first.' })
    setSaving(true)
    setErrors({ fields: {} })
    try {
      onSaved(await updateDetails(finding.id!, change), 'Details saved.')
    } catch (failure) {
      setErrors(changeErrors(failure, 'details'))
      setSaving(false)
    }
  }

  const errorProps = (key: string) => ({
    'aria-invalid': !!errors.fields[key],
    'aria-describedby': errors.fields[key] ? `edit-${key}-error` : undefined,
  })

  return <form className="assignment-form details-form" onSubmit={submit} noValidate aria-label="Edit finding">
    <label htmlFor="edit-title">Title</label>
    <input id="edit-title" value={values.title} maxLength={reportLimits.title} disabled={saving} required
      onChange={set('title')} {...errorProps('title')} />
    <FieldError id="edit-title-error" message={errors.fields.title} />

    <label htmlFor="edit-severity">Severity</label>
    <select id="edit-severity" value={values.severity} disabled={saving} onChange={set('severity')} {...errorProps('severity')}>
      {findingSeverities.map(severity => <option key={severity} value={severity}>{severity}</option>)}
    </select>
    <FieldError id="edit-severity-error" message={errors.fields.severity} />

    <label htmlFor="edit-asset">Asset / component</label>
    <input id="edit-asset" value={values.affectedAsset} maxLength={reportLimits.affectedAsset} disabled={saving}
      required onChange={set('affectedAsset')} {...errorProps('affectedasset')} />
    <FieldError id="edit-affectedasset-error" message={errors.fields.affectedasset} />

    <label htmlFor="edit-description">Description</label>
    <textarea id="edit-description" rows={8} value={values.description} maxLength={reportLimits.description}
      disabled={saving} required onChange={set('description')} {...errorProps('description')} />
    <FieldError id="edit-description-error" message={errors.fields.description} />

    <FormError errors={errors} onReload={onReload} />
    <div className="form-actions">
      <button className="button-primary" type="submit" disabled={saving}>{saving ? 'Saving...' : 'Save changes'}</button>
      <button type="button" onClick={onCancel} disabled={saving}>Cancel</button>
    </div>
  </form>
}
