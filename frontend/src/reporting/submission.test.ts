import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError } from '../api/client'
import { reportLimits, submitReport, validateReport, type PublicReport } from './submission'

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { POST: vi.fn() } }
})

const validReport: PublicReport = {
  title: 'Example vulnerability',
  description: 'Steps to reproduce',
  affectedAsset: 'Public website / login',
  severity: 'high',
  reporterEmail: 'reporter@example.invalid',
}

afterEach(() => vi.resetAllMocks())

describe('public report validation', () => {
  it('accepts a complete report', () => {
    expect(validateReport(validReport)).toEqual({})
  })

  it.each(['title', 'description', 'affectedAsset', 'reporterEmail'] as const)(
    'rejects whitespace-only %s', field => {
      expect(validateReport({ ...validReport, [field]: '   ' })[field]).toBeDefined()
    },
  )

  it.each(['title', 'description', 'affectedAsset', 'reporterEmail'] as const)(
    'enforces the %s length limit', field => {
      const value = field === 'reporterEmail'
        ? `${'a'.repeat(reportLimits[field] - 13)}@example.test`
        : 'a'.repeat(reportLimits[field])
      expect(validateReport({ ...validReport, [field]: value })[field]).toBeUndefined()
      expect(validateReport({ ...validReport, [field]: `a${value}` })[field]).toBeDefined()
    },
  )

  it.each(['', 'urgent', 'HIGH'])('rejects invalid severity %s', severity => {
    expect(validateReport({ ...validReport, severity }).severity).toBeDefined()
  })

  it.each(['missing-at', 'a@@example.test', 'a b@example.test'])('rejects invalid email %s', reporterEmail => {
    expect(validateReport({ ...validReport, reporterEmail }).reporterEmail).toBeDefined()
  })
})

describe('anonymous report submission', () => {
  it('posts JSON without authentication cookies and uses a timeout', async () => {
    vi.mocked(api.POST).mockResolvedValue({ response: new Response(null, { status: 204 }) })
    await submitReport(validReport)
    expect(api.POST).toHaveBeenCalledWith('/public/reports', {
      body: validReport, credentials: 'omit', signal: expect.any(AbortSignal),
    })
  })

  it.each([400, 429, 500])('surfaces HTTP %s instead of acknowledging success', async status => {
    vi.mocked(api.POST).mockRejectedValue(new ApiError(status))
    await expect(submitReport(validReport)).rejects.toHaveProperty('status', status)
  })

  it('surfaces network failures instead of acknowledging success', async () => {
    vi.mocked(api.POST).mockRejectedValue(new TypeError('Network unavailable'))
    await expect(submitReport(validReport)).rejects.toThrow('Network unavailable')
  })
})
