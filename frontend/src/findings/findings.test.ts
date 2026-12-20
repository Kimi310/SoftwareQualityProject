import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError } from '../api/client'
import {
  canAcceptRisk, canAssignFinding, canChangeFinding, canCreateFinding, canViewFindings, createFinding, dueDateToIso, earliestDueDay,
  filtersFromParams, filtersToParams, getFinding, hasFilters, isoToDay, loadAssignableUsers, loadDashboardSummary,
  loadFindingAssignees, loadFindings, pageFromParams, statusNeedsReason, updateAssignment, updateDetails, updateStatus,
} from './findings'
import { validateReport } from '../reporting/submission'

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { GET: vi.fn(), POST: vi.fn(), PATCH: vi.fn() } }
})

const finding = {
  title: 'Example', description: 'Description', affectedAsset: 'Website', severity: 'high',
}
const summary = { ...finding, id: 1, discoveryDate: '2026-11-20', status: 'new', source: 'internal' }

afterEach(() => vi.resetAllMocks())

describe('finding permissions', () => {
  it.each([
    ['analyst', true, true], ['pm', true, true], ['developer', false, true],
    ['auditor', false, true], ['pending', false, false], [undefined, false, false],
  ] as const)('handles %s', (role, create, view) => {
    expect(canCreateFinding(role)).toBe(create)
    expect(canViewFindings(role)).toBe(view)
  })
})

describe('shared finding validation', () => {
  it('does not require a reporter email for an internal finding', () => {
    expect(validateReport({ ...finding, reporterEmail: '' }, 'internal')).toEqual({})
    expect(validateReport({ ...finding, reporterEmail: '' })).toHaveProperty('reporterEmail')
  })

  it('keeps the common required fields and severity validation', () => {
    expect(validateReport({ ...finding, title: ' ', severity: 'urgent' }, 'internal'))
      .toMatchObject({ title: expect.any(String), severity: expect.any(String) })
  })
})

describe('authenticated finding requests', () => {
  it('obtains a CSRF token before posting only the allowed fields', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.POST).mockResolvedValue({ data: summary, response: new Response() })
    const input = { ...finding, status: 'remediated' }
    await createFinding(input)
    expect(api.GET).toHaveBeenCalledWith('/auth/csrf', { signal: expect.any(AbortSignal) })
    expect(api.POST).toHaveBeenCalledWith('/findings', {
      body: finding, headers: { 'X-CSRF-TOKEN': 'csrf' }, signal: expect.any(AbortSignal),
    })
    expect(vi.mocked(api.GET).mock.invocationCallOrder[0])
      .toBeLessThan(vi.mocked(api.POST).mock.invocationCallOrder[0])
  })

  it('does not submit when CSRF acquisition fails', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(401))
    await expect(createFinding(finding)).rejects.toHaveProperty('status', 401)
    expect(api.POST).not.toHaveBeenCalled()
  })

  it('rejects empty verification-token responses', async () => {
    vi.mocked(api.GET).mockResolvedValue({ response: new Response() })
    await expect(createFinding(finding)).rejects.toThrow('verification token')
    expect(api.POST).not.toHaveBeenCalled()
  })

  it.each([400, 403, 500])('surfaces creation failures (%s)', async status => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.POST).mockRejectedValue(new ApiError(status))
    await expect(createFinding(finding)).rejects.toHaveProperty('status', status)
  })

  it('loads the requested findings page', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: [summary], response: new Response() })
    expect(await loadFindings(2)).toEqual([summary])
    expect(api.GET).toHaveBeenCalledWith('/findings', { params: { query: { page: 2 } }, signal: undefined })
  })

  it('does not present a failed list request as an empty list', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(403))
    await expect(loadFindings(1)).rejects.toHaveProperty('status', 403)
  })
})
describe('dashboard summary', () => {
  it('fetches summary and returns typed data', async () => {
    const mockStats = {
      bySeverity: { critical: 2, high: 5 },
      byStatus: { new: 3, triaged: 4 },
      overdueCount: 1,
      totalOpen: 7
    }
    vi.mocked(api.GET).mockResolvedValue({ data: mockStats, response: new Response() })
    const result = await loadDashboardSummary()
    expect(api.GET).toHaveBeenCalledWith('/findings/summary', expect.any(Object))
    expect(result).toEqual(mockStats)
  })

  it('throws when API returns no data', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: null, response: new Response() })
    await expect(loadDashboardSummary()).rejects.toThrow('The API returned no dashboard summary.')
  })

  it('throws when API call fails', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(403))
    await expect(loadDashboardSummary()).rejects.toHaveProperty('status', 403)
  })
})

describe('assignment permissions and helpers', () => {
  it.each([
    ['analyst', true], ['pm', true], ['developer', false], ['auditor', false], ['pending', false], [undefined, false],
  ] as const)('lets only analysts and PMs assign (%s)', (role, expected) => {
    expect(canAssignFinding(role)).toBe(expected)
  })

  it('sends a due day as the end of that local day, in UTC', () => {
    expect(dueDateToIso('2027-02-01')).toBe(new Date(2027, 1, 1, 23, 59, 59).toISOString())
    expect(dueDateToIso('2027-02-01')).toMatch(/Z$/)
    expect(isoToDay(dueDateToIso('2027-02-01'))).toBe('2027-02-01')
    expect(() => dueDateToIso('01/02/2027')).toThrow()
  })

  it('shows no day for a missing due date', () => {
    expect(isoToDay(null)).toBe('')
    expect(isoToDay(undefined)).toBe('')
  })

  it('never offers a due day before today or before discovery', () => {
    const today = new Date(2027, 0, 10, 12)
    expect(earliestDueDay('2027-01-01', today)).toBe('2027-01-10')
    expect(earliestDueDay('2027-03-01', today)).toBe('2027-03-01')
    expect(earliestDueDay(undefined, today)).toBe('2027-01-10')
  })
})

describe('assignment requests', () => {
  const detail = { ...summary, version: 41, assignedToUserId: 7, assignedToName: 'Dana', isOverdue: false }

  it('loads one finding by id', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: detail, response: new Response() })
    expect(await getFinding(1)).toEqual(detail)
    expect(api.GET).toHaveBeenCalledWith('/findings/{id}', { params: { path: { id: 1 } }, signal: undefined })
  })

  it('loads the assignable users', async () => {
    const users = [{ id: 7, displayName: 'Dana', role: 'developer' }]
    vi.mocked(api.GET).mockResolvedValue({ data: users, response: new Response() })
    expect(await loadAssignableUsers()).toEqual(users)
    expect(api.GET).toHaveBeenCalledWith('/users/assignable', { signal: undefined })
  })

  it('surfaces a missing finding', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(404))
    await expect(getFinding(99)).rejects.toHaveProperty('status', 404)
  })

  it('obtains a CSRF token, then sends only the changed fields with the version', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.PATCH).mockResolvedValue({ data: detail, response: new Response() })
    expect(await updateAssignment(1, { assignedToUserId: 7, version: 41 })).toEqual(detail)
    expect(api.PATCH).toHaveBeenCalledWith('/findings/{id}/assignment', {
      params: { path: { id: 1 } }, body: { assignedToUserId: 7, version: 41 },
      headers: { 'X-CSRF-TOKEN': 'csrf' }, signal: expect.any(AbortSignal),
    })
    expect(vi.mocked(api.GET).mock.invocationCallOrder[0])
      .toBeLessThan(vi.mocked(api.PATCH).mock.invocationCallOrder[0])
  })

  it('sends a changed due day as a UTC timestamp', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.PATCH).mockResolvedValue({ data: detail, response: new Response() })
    await updateAssignment(1, { dueDay: '2027-02-01', version: 41 })
    expect(vi.mocked(api.PATCH).mock.calls[0][1]).toMatchObject({
      body: { dueAt: dueDateToIso('2027-02-01'), version: 41 },
    })
    expect(vi.mocked(api.PATCH).mock.calls[0][1]?.body).not.toHaveProperty('assignedToUserId')
  })

  it('does not send the change when CSRF acquisition fails', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(401))
    await expect(updateAssignment(1, { assignedToUserId: 7, version: 41 })).rejects.toHaveProperty('status', 401)
    expect(api.PATCH).not.toHaveBeenCalled()
  })

  it.each([400, 403, 404, 409])('surfaces assignment failures (%s)', async status => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.PATCH).mockRejectedValue(new ApiError(status))
    await expect(updateAssignment(1, { assignedToUserId: 7, version: 41 })).rejects.toHaveProperty('status', status)
  })
})

describe('finding filters in the URL', () => {
  it('reads every filter from the URL', () => {
    const params = new URLSearchParams(
      'status=in+progress&severity=high&assignee=7&asset=+Portal+&q=sql&open=true&page=3')
    expect(filtersFromParams(params)).toEqual({
      status: 'in progress', severity: 'high', assignee: '7', asset: 'Portal', q: 'sql', open: true,
    })
    expect(pageFromParams(params)).toBe(3)
  })

  it('accepts "unassigned" as an owner', () => {
    expect(filtersFromParams(new URLSearchParams('assignee=unassigned')).assignee).toBe('unassigned')
  })

  it.each([
    'status=accepted_risk', 'status=Remediated', 'severity=urgent', 'assignee=abc', 'assignee=0',
    'assignee=-1', 'asset=++', 'q=', 'open=yes',
  ])('drops values the API would reject (%s)', query => {
    expect(hasFilters(filtersFromParams(new URLSearchParams(query)))).toBe(false)
  })

  it.each(['page=0', 'page=-2', 'page=abc', 'page=1.5', 'page=1000001', ''])('falls back to page 1 (%s)', query => {
    expect(pageFromParams(new URLSearchParams(query))).toBe(1)
  })

  it('caps text filters at the API limit', () => {
    expect(filtersFromParams(new URLSearchParams(`q=${'a'.repeat(300)}`)).q).toHaveLength(200)
  })

  it('writes only the filters that are set, and the page only after page 1', () => {
    expect(filtersToParams({}).toString()).toBe('')
    expect(filtersToParams({ severity: 'low', asset: '  ', q: ' sql ', open: false }, 1).toString())
      .toBe('severity=low&q=sql')
    expect(filtersToParams({ overdue: true, severity: 'high' }).toString()).toBe('severity=high&overdue=true')
    expect(filtersFromParams(new URLSearchParams('overdue=true'))).toMatchObject({ overdue: true })
    expect(filtersFromParams(new URLSearchParams('overdue=yes')).overdue).toBeUndefined()
    expect(filtersToParams({ status: 'accepted risk', assignee: 'unassigned', open: true }, 2).toString())
      .toBe('status=accepted+risk&assignee=unassigned&open=true&page=2')
  })

  it('round-trips through the URL', () => {
    const filters = { status: 'triaged', severity: 'critical', assignee: '12', asset: 'Portal', q: 'xss', open: true }
    expect(filtersFromParams(filtersToParams(filters, 4))).toEqual(filters)
  })
})

describe('filtered finding requests', () => {
  it('sends the filters that are set with the page', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: [summary], response: new Response() })
    await loadFindings(2, { status: 'new', assignee: 'unassigned', asset: ' portal ', q: '', open: true })
    expect(api.GET).toHaveBeenCalledWith('/findings', {
      params: { query: { page: 2, status: 'new', assignee: 'unassigned', asset: 'portal', open: true } },
      signal: undefined,
    })
  })

  it('loads the owners offered by the owner filter', async () => {
    const owners = [{ id: 7, displayName: 'Dana' }]
    vi.mocked(api.GET).mockResolvedValue({ data: owners, response: new Response() })
    expect(await loadFindingAssignees()).toEqual(owners)
    expect(api.GET).toHaveBeenCalledWith('/findings/assignees', { signal: undefined })
  })

  it('surfaces rejected filters', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(400))
    await expect(loadFindings(1, { severity: 'low' })).rejects.toHaveProperty('status', 400)
  })
})

describe('changing findings (FIND-06)', () => {
  it.each([
    ['analyst', 1, null, true], ['pm', 1, 2, true], ['developer', 1, 1, true], ['developer', 1, 2, false],
    ['developer', 1, null, false], ['developer', undefined, undefined, false], ['auditor', 1, 1, false],
    ['pending', 1, 1, false], [undefined, 1, 1, false],
  ] as const)('lets %s (user %s) change a finding owned by %s: %s', (role, userId, owner, allowed) => {
    expect(canChangeFinding(role, userId, owner)).toBe(allowed)
  })

  it('lets only PMs accept a risk, and asks for a reason only when closing', () => {
    expect(['analyst', 'developer', 'pm', 'auditor'].filter(canAcceptRisk)).toEqual(['pm'])
    expect(['new', 'triaged', 'in progress', 'remediated', 'accepted risk'].filter(statusNeedsReason))
      .toEqual(['remediated', 'accepted risk'])
  })

  const detail = { id: 1, status: 'remediated', version: 42 }

  it('sends a status change with a trimmed reason and the CSRF token', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.PATCH).mockResolvedValue({ data: detail, response: new Response() })
    expect(await updateStatus(1, { status: 'remediated', reason: '  Patched.  ', version: 41 })).toEqual(detail)
    expect(api.PATCH).toHaveBeenCalledWith('/findings/{id}/status', {
      params: { path: { id: 1 } }, body: { status: 'remediated', reason: 'Patched.', version: 41 },
      headers: { 'X-CSRF-TOKEN': 'csrf' }, signal: expect.any(AbortSignal),
    })
  })

  it('leaves out an empty reason', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.PATCH).mockResolvedValue({ data: detail, response: new Response() })
    await updateStatus(1, { status: 'triaged', reason: '   ', version: 41 })
    expect(vi.mocked(api.PATCH).mock.calls[0][1]).toMatchObject({ body: { status: 'triaged', version: 41 } })
    expect(vi.mocked(api.PATCH).mock.calls[0][1]?.body).not.toHaveProperty('reason')
  })

  it('sends only the changed details', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.PATCH).mockResolvedValue({ data: detail, response: new Response() })
    await updateDetails(1, { severity: 'low', version: 41 })
    expect(api.PATCH).toHaveBeenCalledWith('/findings/{id}', {
      params: { path: { id: 1 } }, body: { severity: 'low', version: 41 },
      headers: { 'X-CSRF-TOKEN': 'csrf' }, signal: expect.any(AbortSignal),
    })
  })
})
