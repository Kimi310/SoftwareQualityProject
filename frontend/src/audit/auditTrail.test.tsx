import { renderToStaticMarkup } from 'react-dom/server'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { api } from '../api/client'
import { AuditTable } from '../pages/AuditTrailPage'
import {
  auditFiltersFromParams, auditFiltersToParams, describeActor, describeEvent, endOfDay, loadAuditEvents,
  NotAllowedError, parseFindingReference, startOfDay, verifyAuditTrail, type AuditEvent,
} from './auditTrail'

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { GET: vi.fn(), POST: vi.fn(), PATCH: vi.fn() } }
})

afterEach(() => vi.resetAllMocks())

const ok = <T,>(data: T) => ({ data, response: new Response() })

describe('requests are refused in the browser for other roles', () => {
  it.each(['analyst', 'developer', 'pending', 'Auditor', undefined, null])('sends nothing for %j', async role => {
    await expect(loadAuditEvents(role, 1, {})).rejects.toBeInstanceOf(NotAllowedError)
    await expect(verifyAuditTrail(role)).rejects.toBeInstanceOf(NotAllowedError)
    expect(api.GET).not.toHaveBeenCalled()
  })

  it('sends only the filters that are set', async () => {
    vi.mocked(api.GET).mockResolvedValue(ok([]) as never)
    await loadAuditEvents('auditor', 2, { finding: 44, action: 'status_changed' })
    expect(api.GET).toHaveBeenCalledWith('/audit-events', {
      params: { query: { page: 2, findingId: 44, action: 'status_changed' } }, signal: undefined,
    })
  })

  it('sends days as the start and end of the local day', async () => {
    vi.mocked(api.GET).mockResolvedValue(ok([]) as never)
    await loadAuditEvents('pm', 1, { from: '2027-01-05', to: '2027-01-06', actor: 9 })
    expect(api.GET).toHaveBeenCalledWith('/audit-events', {
      params: { query: { page: 1, actorUserId: 9, from: startOfDay('2027-01-05'), to: endOfDay('2027-01-06') } },
      signal: undefined,
    })
    expect(new Date(endOfDay('2027-01-06')).getTime() - new Date(startOfDay('2027-01-06')).getTime())
      .toBe(24 * 60 * 60 * 1000 - 1)
  })

  it('verifies the chain for PMs', async () => {
    vi.mocked(api.GET).mockResolvedValue(ok({ intact: true, eventCount: 3 }) as never)
    expect(await verifyAuditTrail('pm')).toEqual({ intact: true, eventCount: 3 })
    expect(api.GET).toHaveBeenCalledWith('/audit-events/integrity', { signal: undefined })
  })
})

describe('filters in the URL', () => {
  it('round-trip and drop anything invalid', () => {
    const filters = { finding: 44, action: 'details_edited', actor: 9, from: '2027-01-01', to: '2027-01-31' } as const
    expect(auditFiltersFromParams(auditFiltersToParams(filters, 3))).toEqual(filters)
    expect(auditFiltersToParams(filters, 3).get('page')).toBe('3')
    expect(auditFiltersFromParams(new URLSearchParams(
      'finding=x&action=dropped_table&actor=-1&from=2027-13-45&to=yesterday'))).toEqual({})
  })

  it.each([['44', 44], ['FND-0044', 44], ['fnd44', 44], [' 7 ', 7], ['0', undefined], ['FND-', undefined],
    ['44; DROP', undefined], ['99999999999', undefined]])('reads finding %j as %j', (text, id) => {
    expect(parseFindingReference(text)).toBe(id)
  })
})

const base: AuditEvent = {
  id: 1, findingId: 44, findingTitle: 'SQL injection', actorType: 'user', actorUserId: 9, actorName: 'Pat',
  actorRole: 'pm', action: 'status_changed', occurredAt: '2027-01-05T09:00:00Z', traceId: null, chainSeq: 12,
}

describe('describing events', () => {
  it('shows changes and the reason', () => {
    expect(describeEvent({ ...base, details: {
      changes: [{ field: 'status', from: 'new', to: 'accepted risk' }], reason: 'Retiring the host.',
    } })).toEqual([
      { kind: 'change', field: 'status', from: 'new', to: 'accepted risk' },
      { kind: 'reason', text: 'Retiring the host.' },
    ])
  })

  it('names fields in words and marks hashed descriptions', () => {
    expect(describeEvent({ ...base, action: 'details_edited', details: { changes: [
      { field: 'assignedToUserId', to: '7' },
      { field: 'description', from: 'sha256:aaa', to: 'sha256:bbb' },
    ] } })).toEqual([
      { kind: 'change', field: 'assignee', from: undefined, to: '7' },
      { kind: 'hashed', field: 'description', from: 'sha256:aaa', to: 'sha256:bbb' },
    ])
  })

  it('shows attachments, creation snapshots and changes made outside the app', () => {
    expect(describeEvent({ ...base, action: 'attachment_added',
      details: { attachment: { id: 3, fileName: 'scan.txt', sizeBytes: 2048, sha256: 'abc' } } }))
      .toEqual([{ kind: 'attachment', fileName: 'scan.txt', sizeBytes: 2048, sha256: 'abc' }])
    expect(describeEvent({ ...base, action: 'finding_created',
      details: { finding: { title: 'XSS', severity: 'high', asset: 'Web' } } }))
      .toEqual([{ kind: 'snapshot', title: 'XSS', severity: 'high', asset: 'Web' }])
    expect(describeEvent({ ...base, action: 'changed_outside_app',
      details: { changes: [{ field: 'description' }, { field: 'dueAt' }] } }))
      .toEqual([{ kind: 'fields', fields: ['description', 'due date'] }])
  })

  it.each([null, undefined, 'text', 42, [], { changes: 'nope' }, { changes: [null, 3, {}] }, { attachment: {} }])(
    'ignores an unexpected shape (%j)', details => {
      expect(() => describeEvent({ ...base, details })).not.toThrow()
    })

  it('names every kind of actor', () => {
    expect(describeActor(base)).toBe('Pat (PM)')
    expect(describeActor({ ...base, actorType: 'public_reporter', actorName: null, actorUserId: null }))
      .toBe('Public reporter')
    expect(describeActor({ ...base, actorType: 'system', actorName: 'vms', actorUserId: null })).toBe('System (vms)')
  })

  it('renders user text as text, never as HTML', () => {
    const markup = renderToStaticMarkup(<MemoryRouter><AuditTable onActor={() => {}} events={[{
      ...base, findingTitle: '<img src=x onerror=alert(1)>',
      details: { changes: [{ field: 'status', from: 'new', to: 'remediated' }], reason: '<script>alert(1)</script>' },
    }]} /></MemoryRouter>)
    expect(markup).not.toContain('<script>')
    expect(markup).not.toContain('<img')
    expect(markup).toContain('&lt;script&gt;')
    expect(markup).toContain('Status changed')
    expect(markup).toContain('href="/findings/44"')
  })
})
