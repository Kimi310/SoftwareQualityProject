import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client'
import type { AssignableUser, FindingDetail } from '../findings/findings'
import { saveErrors } from '../findings/assignmentErrors'
import { FindingDetailView } from './FindingDetailPage'

const finding: FindingDetail = {
  id: 12, title: 'SQL injection in login form', description: 'Line one\n<script>alert(1)</script>',
  affectedAsset: 'Customer portal', severity: 'critical', discoveryDate: '2026-11-20', status: 'in progress',
  source: 'internal', assignedToUserId: 7, assignedToName: 'Dana Developer', dueAt: '2026-12-01T22:59:59Z',
  isOverdue: true, version: 41,
}
const users: AssignableUser[] = [
  { id: 3, displayName: 'Alex Analyst', role: 'analyst' },
  { id: 7, displayName: 'Dana Developer', role: 'developer' },
]

function render(props: Partial<Parameters<typeof FindingDetailView>[0]> = {}) {
  return renderToStaticMarkup(<FindingDetailView finding={finding} users={users} canAssign={false}
    onSaved={() => {}} onReload={() => {}} {...props} />)
}

describe('FindingDetailView', () => {
  it('shows the finding, its owner and the overdue badge read-only for viewers', () => {
    const markup = render()
    expect(markup).toContain('FND-0012')
    expect(markup).toContain('SQL injection in login form')
    expect(markup).toContain('Dana Developer')
    expect(markup).toContain('Overdue')
    expect(markup).not.toContain('<select')
    expect(markup).not.toContain('Save assignment')
  })

  it('escapes the description instead of rendering it as HTML', () => {
    const markup = render()
    expect(markup).not.toContain('<script>')
    expect(markup).toContain('&lt;script&gt;')
  })

  it('shows an unassigned finding without a due date to viewers', () => {
    const markup = render({ finding: { ...finding, assignedToUserId: null, assignedToName: null, dueAt: null } })
    expect(markup).toContain('Unassigned')
    expect(markup).toContain('No due date')
  })

  it('lets assigners pick an assignee and a due date', () => {
    const markup = render({ canAssign: true })
    expect(markup).toContain('<select')
    expect(markup).toContain('Alex Analyst (analyst)')
    expect(markup).toMatch(/<input[^>]*type="date"/)
    expect(markup).toContain('Save assignment')
  })

  it('keeps an owner who can no longer be assigned visible but not selectable', () => {
    const markup = render({ canAssign: true, users: [users[0]] })
    expect(markup).toMatch(/<option value="7" disabled=""[^>]*>Dana Developer \(no longer assignable\)<\/option>/)
  })

  it('shows "Unassigned" as a placeholder that cannot be chosen again', () => {
    const markup = render({
      canAssign: true, finding: { ...finding, assignedToUserId: null, assignedToName: null },
    })
    expect(markup).toMatch(/<option value="" disabled=""[^>]*>Unassigned<\/option>/)
  })

  it('confirms a saved assignment', () => {
    expect(render({ canAssign: true, saved: true })).toContain('Assignment saved.')
  })
})

describe('assignment save errors', () => {
  it('asks the user to reload on a conflict', () => {
    expect(saveErrors(new ApiError(409))).toMatchObject({ conflict: true, form: expect.stringContaining('Reload') })
  })

  it('puts validation messages next to the right field', () => {
    expect(saveErrors(new ApiError(400, undefined, {
      AssignedToUserId: ['The assignee must be an active analyst, developer or PM.'],
      DueAt: ['The due date must be in the future.'],
    }))).toEqual({
      assignee: 'The assignee must be an active analyst, developer or PM.',
      dueAt: 'The due date must be in the future.',
    })
    expect(saveErrors(new ApiError(400, undefined, { '$.dueAt': ['Bad timestamp.'] })))
      .toEqual({ dueAt: 'Bad timestamp.' })
  })

  it.each([401, 403, 404, 500])('explains other failures (%s)', status => {
    expect(saveErrors(new ApiError(status)).form).toBeTruthy()
  })

  it('handles network failures', () => {
    expect(saveErrors(new TypeError('Failed to fetch')).form).toContain('Could not save')
  })
})
