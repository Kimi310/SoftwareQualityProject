import { useState } from 'react'
import { useAuth } from '../auth/context'
import { FindingForm } from '../components/FindingForm'
import { Icon } from '../components/Icon'
import { submitReport } from '../reporting/submission'

export function ReportingPage() {
  const { session } = useAuth()
  const [submitted, setSubmitted] = useState(false)
  if (submitted) return (
    <section className="panel report-received" role="status">
      <span className="received-icon"><Icon name="check" size={30} /></span>
      <p className="eyebrow">Submission complete</p>
      <h1>Report received</h1>
      <p>Thank you for reporting a vulnerability. Your submission has been saved for review.</p>
      <p>Reports and their details are not publicly accessible.</p>
    </section>
  )

  return (
    <section className="reporting-page">
      <header className="page-heading">
        <div>
          <p className="eyebrow">Responsible reporting</p>
          <h1>Report a vulnerability</h1>
          <p>Found something that needs our attention? Help us make things safer.</p>
        </div>
      </header>
      <div className="reporting-intro">
        <Icon name="lock" size={20} />
        <div><strong>{session.status === 'anonymous' && 'No account needed. '}No public disclosure.</strong>
          <p>Your report is saved for review, not published. Please leave out passwords, access tokens, and unnecessary personal data.</p>
        </div>
      </div>
      <div className="panel">
      <div className="report-panel-heading">
        <h2>Tell us what you found</h2>
        <p>The discovery date is recorded as today (UTC).</p>
      </div>
      <FindingForm mode="public" onSubmit={submitReport} onSuccess={() => setSubmitted(true)} />
      </div>
    </section>
  )
}
