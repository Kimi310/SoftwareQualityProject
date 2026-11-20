import { useState } from 'react'
import { FindingForm } from '../components/FindingForm'
import { submitReport } from '../reporting/submission'

export function ReportingPage() {
  const [submitted, setSubmitted] = useState(false)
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
      <FindingForm mode="public" onSubmit={submitReport} onSuccess={() => setSubmitted(true)} />
    </section>
  )
}
