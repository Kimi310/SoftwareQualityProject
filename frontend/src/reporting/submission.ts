import { api } from '../api/client'
import type { components } from '../api/schema'

export type PublicReport = components['schemas']['PublicReportRequest']
export type ReportErrors = Partial<Record<keyof PublicReport, string>>

export const reportLimits = { title: 200, description: 10000, affectedAsset: 200, reporterEmail: 254 }
export const severities = ['critical', 'high', 'medium', 'low'] as const

export function validateReport(report: Partial<PublicReport>, mode: 'public' | 'internal' = 'public'): ReportErrors {
  const errors: ReportErrors = {}
  for (const field of ['title', 'description', 'affectedAsset', 'reporterEmail'] as const) {
    if (field === 'reporterEmail' && mode === 'internal') continue
    const value = report[field]?.trim() ?? ''
    if (!value) errors[field] = 'This field is required.'
    else if (value.length > reportLimits[field])
      errors[field] = `Use no more than ${reportLimits[field]} characters.`
  }
  if (!severities.some(severity => severity === report.severity))
    errors.severity = 'Choose a severity.'
  if (mode === 'public' && !errors.reporterEmail && !/^[^\s@]+@[^\s@]+$/.test(report.reporterEmail ?? ''))
    errors.reporterEmail = 'Enter a valid email address.'
  return errors
}

export async function submitReport(report: PublicReport) {
  await api.POST('/public/reports', {
    body: report,
    credentials: 'omit',
    signal: AbortSignal.timeout(15000),
  })
}
