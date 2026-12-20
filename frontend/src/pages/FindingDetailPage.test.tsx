import { renderToStaticMarkup } from 'react-dom/server'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client'
import type { AssignableUser, FindingDetail } from '../findings/findings'
import { changeErrors, saveErrors } from '../findings/assignmentErrors'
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

const analyst = { id: 3, role: 'analyst' }
const developer = { id: 7, role: 'developer' }
const pm = { id: 5, role: 'pm' }

function render(props: Partial<Parameters<typeof FindingDetailView>[0]> = {}) {
  return renderToStaticMarkup(<MemoryRouter>
    <FindingDetailView finding={finding} users={users} viewer={{ id: 9, role: 'auditor' }}
      onSaved={() => {}} onReload={() => {}} {...props} />
  </MemoryRouter>)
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

  it('tells assigners when there is no due date yet, as viewers are told', () => {
    expect(render({ viewer: analyst, finding: { ...finding, dueAt: null } })).toContain('No due date yet.')
    expect(render({ viewer: analyst })).not.toContain('No due date')
  })

  it.each([analyst, pm])('lets $role pick an assignee and a due date', viewer => {
    const markup = render({ viewer })
    expect(markup).toContain('<select')
    expect(markup).toContain('Alex Analyst (analyst)')
    expect(markup).toMatch(/<input[^>]*type="date"/)
    expect(markup).toContain('Save assignment')
  })

  it('keeps an owner who can no longer be assigned visible but not selectable', () => {
    const markup = render({ viewer: analyst, users: [users[0]] })
    expect(markup).toMatch(/<option value="7" disabled=""[^>]*>Dana Developer \(no longer assignable\)<\/option>/)
  })

  it('shows "Unassigned" as a placeholder that cannot be chosen again', () => {
    const markup = render({
      viewer: analyst, finding: { ...finding, assignedToUserId: null, assignedToName: null },
    })
    expect(markup).toMatch(/<option value="" disabled=""[^>]*>Unassigned<\/option>/)
  })

  it('confirms a saved assignment', () => {
    expect(render({ viewer: analyst, notice: 'Assignment saved.' })).toContain('Assignment saved.')
  })
})

describe('status and edit controls', () => {
  it('are hidden from people who may not change the finding', () => {
    const markup = render()
    expect(markup).not.toContain('Save status')
    expect(markup).not.toContain('Edit details')
  })

  it.each([null, 8])('keeps a developer read-only when the owner is %s', assignedToUserId => {
    const markup = render({ viewer: developer, finding: { ...finding, assignedToUserId } })
    expect(markup).not.toContain('<form')
    expect(markup).not.toContain('Edit details')
  })

  it.each([analyst, pm, developer])('lets $role change status and edit details on this finding', viewer => {
    const markup = render({ viewer })
    expect(markup).toContain('Save status')
    expect(markup).toContain('Edit details')
    expect(markup).toMatch(/<option value="triaged">triaged<\/option>/)
    if (viewer.role === 'developer') expect(markup).not.toContain('Save assignment')
  })

  it('offer accepted risk only to PMs', () => {
    expect(render({ viewer: developer })).not.toContain('value="accepted risk"')
    expect(render({ viewer: analyst })).not.toContain('value="accepted risk"')
    expect(render({ viewer: pm })).toMatch(/<option value="accepted risk">/)
  })

  it('show a finding that is already an accepted risk as such, even to non-PMs', () => {
    const markup = render({ viewer: developer, finding: { ...finding, status: 'accepted risk' } })
    expect(markup).toMatch(/<option value="accepted risk" disabled="" selected=""/)
  })
})

describe('status and edit save errors', () => {
  it('asks the user to reload on a conflict', () => {
    expect(changeErrors(new ApiError(409), 'status')).toMatchObject({ conflict: true, form: expect.stringContaining('Reload') })
  })

  it('puts validation messages next to the right field, whatever the casing', () => {
    expect(changeErrors(new ApiError(400, undefined, {
      Reason: ['Give a reason for closing this finding.'], '$.affectedAsset': ['Too long.'],
    }), 'status')).toEqual({
      fields: { reason: 'Give a reason for closing this finding.', affectedasset: 'Too long.' },
    })
    expect(changeErrors(new ApiError(400, undefined, { '': ['Change at least one field.'] }), 'details'))
      .toEqual({ fields: {}, form: 'Change at least one field.' })
  })

  it.each([401, 403, 404, 413, 500])('explains other failures (%s)', status => {
    expect(changeErrors(new ApiError(status), 'details').form).toBeTruthy()
  })

  it('handles network failures', () => {
    expect(changeErrors(new TypeError('Failed to fetch'), 'status').form).toContain('Could not save the status')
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
