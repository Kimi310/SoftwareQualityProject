import { renderToStaticMarkup } from 'react-dom/server'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import { daysOverdue, type FindingSummaryStats } from '../findings/findings'
import { DashboardView } from './DashboardPage'

const now = new Date('2027-01-10T09:00:00Z')

const summary: FindingSummaryStats = {
  bySeverity: { critical: 2, high: 3, medium: 1, low: 1 },
  byStatus: { new: 3, triaged: 2, 'in progress': 2 },
  allByStatus: { new: 3, triaged: 2, 'in progress': 2, remediated: 4, 'accepted risk': 1 },
  total: 12,
  totalOpen: 7,
  sla: { onTrack: 3, overdue: 2, noDueDate: 2, compliancePercent: 60 },
  overdueBySeverity: { critical: 1, high: 1 },
  mostOverdue: [
    { id: 44, title: 'SQL injection', severity: 'critical', dueAt: '2027-01-01T12:00:00Z', assignedToName: 'Dana' },
    { id: 7, title: '<b>Old TLS</b>', severity: 'high', dueAt: '2027-01-10T01:00:00Z', assignedToName: null },
  ],
}

function render(stats: FindingSummaryStats) {
  return renderToStaticMarkup(<MemoryRouter><DashboardView summary={stats} now={now} /></MemoryRouter>)
}

function text(markup: string) {
  return markup.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ')
}

describe('the dashboard', () => {
  it('shows compliance with a text label, not only a coloured bar', () => {
    const page = text(render(summary))
    expect(page).toContain('60% on track')
    expect(page).toContain('3 of 5 open findings with a due date are on track')
    expect(render(summary)).toContain('aria-valuenow="60"')
  })

  it('shows on track, overdue and no due date, and says closed findings are left out', () => {
    const page = text(render(summary))
    expect(page).toMatch(/On track 3 Overdue 2 No due date 2/)
    expect(page).toContain('Remediated and accepted-risk findings are closed and never overdue')
  })

  it('lists the overdue findings with links, days late and owner', () => {
    const markup = render(summary)
    expect(markup).toContain('href="/findings/44"')
    expect(markup).toContain('href="/findings?overdue=true"')
    expect(text(markup)).toContain('View all overdue (2)')
    expect(text(markup)).toContain('FND-0044 SQL injection critical')
    expect(text(markup)).toContain('8 days')
    expect(text(markup)).toContain('Less than a day')
    expect(text(markup)).toContain('Unassigned')
    expect(markup).not.toContain('<b>Old TLS</b>')
  })

  it('separates open status counts from the breakdown including closed findings', () => {
    const page = text(render(summary))
    expect(page).toContain('Open findings by status (7 open) 3 New 2 Triaged 2 In progress All findings by status')
    expect(page).toContain('All findings by status (12 in total) 3 New 2 Triaged 2 In progress 4 Remediated 1 Accepted risk')
    expect(page).toContain('Open findings by severity (7 open)')
    expect(page).toMatch(/2 Critical 1 overdue/)
  })

  it('says so when there is nothing to measure or nothing overdue', () => {
    const page = text(render({
      ...summary, sla: { onTrack: 0, overdue: 0, noDueDate: 4, compliancePercent: null }, mostOverdue: [],
      overdueBySeverity: {},
    }))
    expect(page).toContain('No due dates set')
    expect(page).toContain('Nothing is overdue.')
    expect(page).not.toContain('View all overdue')
    expect(page).not.toContain('% on track')
  })
})

describe('days overdue', () => {
  it('counts whole days and never goes below zero', () => {
    expect(daysOverdue('2027-01-09T09:00:00Z', now)).toBe(1)
    expect(daysOverdue('2027-01-09T09:00:01Z', now)).toBe(0)
    expect(daysOverdue('2027-01-11T00:00:00Z', now)).toBe(0)
  })
})
