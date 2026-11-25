import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError } from '../api/client'
import { canCreateFinding, canViewFindings, createFinding, loadFindings, loadDashboardSummary } from './findings'
import { validateReport } from '../reporting/submission'

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { GET: vi.fn(), POST: vi.fn() } }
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
