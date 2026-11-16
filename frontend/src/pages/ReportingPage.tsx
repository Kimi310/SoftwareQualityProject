import { useRef, useState, type FormEvent } from 'react'
import { ApiError } from '../api/client'
import { reportLimits, severities, submitReport, validateReport, type PublicReport, type ReportErrors } from '../reporting/submission'
import './ReportingPage.css'

export function ReportingPage() {
  const [errors, setErrors] = useState<ReportErrors>({})
  const [failure, setFailure] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [submitted, setSubmitted] = useState(false)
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
    const validationErrors = validateReport(report)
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
      await submitReport(report)
      form.reset()
      setSubmitted(true)
    } catch (error) {
      if (error instanceof ApiError && error.status === 400) {
        const fieldErrors: ReportErrors = {}
        for (const field of ['title', 'description', 'affectedAsset', 'severity', 'reporterEmail'] as const) {
          const entry = Object.entries(error.validationErrors)
            .find(([key]) => key.toLowerCase() === field.toLowerCase())
          if (entry) fieldErrors[field] = entry[1].join(' ')
        }
        setErrors(fieldErrors)
        setFailure('Please check your submission and correct the highlighted fields.')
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

  if (submitted) return (
    <section className="reporting-page" role="status">
      <h1>Report received</h1>
      <p>Thank you for reporting a vulnerability. Your submission has been saved for review.</p>
      <p>Reports and their details are not publicly accessible.</p>
    </section>
  )

  return (
    <section className="reporting-page">
      <h1>Report a vulnerability</h1>
      <p>No account is required. All fields are required. The discovery date is recorded as today (UTC).</p>
      <p>Describe the affected asset or component without including passwords, access tokens, or unnecessary personal data.</p>
      <form onSubmit={handleSubmit} noValidate aria-busy={submitting}>
        <fieldset disabled={submitting}>
          <legend>Vulnerability details</legend>
          <label htmlFor="report-title">Title</label>
          <input id="report-title" name="title" required maxLength={reportLimits.title}
            aria-invalid={Boolean(errors.title)} aria-describedby="report-title-error" />
          <span id="report-title-error" className="report-error">{errors.title}</span>

          <label htmlFor="report-description">Description</label>
          <textarea id="report-description" name="description" rows={8} required maxLength={reportLimits.description}
            aria-invalid={Boolean(errors.description)} aria-describedby="report-description-error" />
          <span id="report-description-error" className="report-error">{errors.description}</span>

          <label htmlFor="report-asset">Affected asset / component</label>
          <input id="report-asset" name="affectedAsset" required maxLength={reportLimits.affectedAsset}
            aria-invalid={Boolean(errors.affectedAsset)} aria-describedby="report-asset-error" />
          <span id="report-asset-error" className="report-error">{errors.affectedAsset}</span>

          <label htmlFor="report-severity">Severity</label>
          <select id="report-severity" name="severity" defaultValue="" required
            aria-invalid={Boolean(errors.severity)} aria-describedby="report-severity-error">
            <option value="" disabled>Choose severity</option>
            {severities.map(severity => <option key={severity} value={severity}>
              {severity[0].toUpperCase() + severity.slice(1)}
            </option>)}
          </select>
          <span id="report-severity-error" className="report-error">{errors.severity}</span>

          <label htmlFor="report-email">Contact email</label>
          <input id="report-email" name="reporterEmail" type="email" autoComplete="email" required
            maxLength={reportLimits.reporterEmail} aria-invalid={Boolean(errors.reporterEmail)}
            aria-describedby="report-email-error" />
          <span id="report-email-error" className="report-error">{errors.reporterEmail}</span>
          {failure && <p role="alert" className="report-error">{failure}</p>}
          <button type="submit">{submitting ? 'Submitting...' : 'Submit report'}</button>
        </fieldset>
      </form>
    </section>
  )
}
