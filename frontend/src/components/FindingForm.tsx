import { useRef, useState, type FormEvent } from 'react'
import { ApiError } from '../api/client'
import { Icon } from './Icon'
import { reportLimits, severities, validateReport, type PublicReport, type ReportErrors } from '../reporting/submission'
import '../pages/ReportingPage.css'

export function FindingForm({ mode, onSubmit, onSuccess }: {
  mode: 'public' | 'internal'
  onSubmit: (report: PublicReport) => Promise<void>
  onSuccess: () => void
}) {
  const [errors, setErrors] = useState<ReportErrors>({})
  const [failure, setFailure] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const pending = useRef(false)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current) return
    const form = event.currentTarget
    const data = new FormData(form)
    const report: PublicReport = {
      title: String(data.get('title') ?? '').trim(),
      description: String(data.get('description') ?? '').trim(),
      affectedAsset: String(data.get('affectedAsset') ?? '').trim(),
      severity: String(data.get('severity') ?? ''),
      reporterEmail: String(data.get('reporterEmail') ?? '').trim(),
    }
    const validationErrors = validateReport(report, mode)
    setErrors(validationErrors)
    setFailure('')
    if (Object.keys(validationErrors).length) {
      const invalid = form.querySelector<HTMLElement>(`[name="${Object.keys(validationErrors)[0]}"]`)
      invalid?.focus()
      return
    }

    pending.current = true
    setSubmitting(true)
    try {
      await onSubmit(report)
      form.reset()
      onSuccess()
    } catch (error) {
      if (error instanceof ApiError && error.status === 400) {
        const fieldErrors: ReportErrors = {}
        for (const field of ['title', 'description', 'affectedAsset', 'severity', 'reporterEmail'] as const) {
          const entry = Object.entries(error.validationErrors)
            .find(([key]) => key.toLowerCase() === field.toLowerCase())
          if (entry) fieldErrors[field] = entry[1].join(' ')
        }
        setErrors(fieldErrors)
        setFailure('Please check your submission and correct any highlighted fields. If there are none, refresh the page and try again.')
      } else if (error instanceof ApiError && error.status === 401) {
        setFailure('Your session has expired. Please sign in again before submitting.')
      } else if (error instanceof ApiError && error.status === 403) {
        setFailure(mode === 'public'
          ? 'Sign out before submitting a public report.'
          : 'You do not have permission to create findings, or your account is inactive.')
      } else if (error instanceof ApiError && error.status === 429) {
        setFailure('Too many submissions. Please wait up to 10 minutes before trying again.')
      } else if (error instanceof ApiError && error.status === 413) {
        setFailure('Your report is too large. Please shorten the description.')
      } else {
        setFailure('We could not confirm your submission. Your report may have been received. Please check your connection before trying again.')
      }
    } finally {
      pending.current = false
      setSubmitting(false)
    }
  }

  return (
    <form className="finding-form" onSubmit={handleSubmit} noValidate aria-busy={submitting}>
      <fieldset disabled={submitting}>
        <legend className="sr-only">Vulnerability details</legend>
        <div className="finding-field field-full">
        <label htmlFor="report-title">Title</label>
        <input id="report-title" name="title" required maxLength={reportLimits.title}
          placeholder="A short, descriptive summary of the vulnerability"
          aria-invalid={Boolean(errors.title)} aria-describedby="report-title-error" />
        <span id="report-title-error" className="report-error">{errors.title}</span>
        </div>

        <div className="finding-field field-full">
        <label htmlFor="report-description">Description</label>
        <textarea id="report-description" name="description" rows={6} required maxLength={reportLimits.description}
          placeholder="What did you find? Include the impact and steps to reproduce."
          aria-invalid={Boolean(errors.description)} aria-describedby="report-description-hint report-description-error" />
        <span id="report-description-hint" className="field-hint">Up to 10,000 characters. Do not include passwords or access tokens.</span>
        <span id="report-description-error" className="report-error">{errors.description}</span>
        </div>

        <div className="finding-field">
        <label htmlFor="report-asset">Affected asset / component</label>
        <input id="report-asset" name="affectedAsset" required maxLength={reportLimits.affectedAsset}
          placeholder="e.g. Customer portal / sign-in"
          aria-invalid={Boolean(errors.affectedAsset)} aria-describedby="report-asset-error" />
        <span id="report-asset-error" className="report-error">{errors.affectedAsset}</span>
        </div>

        <div className="finding-field">
        <label htmlFor="report-severity">Severity</label>
        <select id="report-severity" name="severity" defaultValue="" required
          aria-invalid={Boolean(errors.severity)} aria-describedby="report-severity-error">
          <option value="" disabled>Choose severity</option>
          {severities.map(severity => <option key={severity} value={severity}>
            {severity[0].toUpperCase() + severity.slice(1)}
          </option>)}
        </select>
        <span id="report-severity-error" className="report-error">{errors.severity}</span>
        </div>

        {mode === 'public' && <div className="finding-field field-full">
          <label htmlFor="report-email">Contact email</label>
          <input id="report-email" name="reporterEmail" type="email" autoComplete="email" required
            placeholder="you@example.com"
            maxLength={reportLimits.reporterEmail} aria-invalid={Boolean(errors.reporterEmail)}
            aria-describedby="report-email-hint report-email-error" />
          <span id="report-email-hint" className="field-hint">A contact address for follow-up about this report.</span>
          <span id="report-email-error" className="report-error">{errors.reporterEmail}</span>
        </div>}
        {failure && <p role="alert" className="notice notice-error field-full">{failure}</p>}
        <div className="form-actions field-full">
          <span>All fields are required.</span>
          <button className="button-primary" type="submit">
            {submitting ? 'Submitting...' : mode === 'public' ? 'Submit report' : 'Create finding'}
            <Icon name="arrow" size={16} />
          </button>
        </div>
      </fieldset>
    </form>
  )
}
