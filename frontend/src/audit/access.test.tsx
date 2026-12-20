import { renderToStaticMarkup } from 'react-dom/server'
import { createMemoryRouter, MemoryRouter, RouterProvider } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { api } from '../api/client'
import { AuthContext, type SessionState } from '../auth/context'
import { RequireRole } from '../auth/RequireRole'
import { Navbar } from '../components/Navbar'
import { FindingDetailView } from '../pages/FindingDetailPage'
import { AuditTrailRoute } from './AuditTrailRoute'
import { canReadAuditTrail } from './permissions'

// Records whether the lazily loaded page module was ever imported (it should only be for PMs and auditors).
const pageLoads = vi.hoisted(() => ({ count: 0 }))
vi.mock('../pages/AuditTrailPage', () => {
  pageLoads.count++
  return { default: () => <p>AUDIT PAGE</p> }
})

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { GET: vi.fn(), POST: vi.fn(), PATCH: vi.fn() } }
})

afterEach(() => vi.clearAllMocks())

function session(role: string | null): SessionState {
  return role === null
    ? { status: 'anonymous', user: null, error: null }
    : {
      status: 'authenticated', error: null,
      user: { id: 3, role, username: 'u', displayName: 'Test User', issuer: 'i', subject: 's', name: 'Test', email: null },
    }
}

function withSession(role: string | null, children: React.ReactNode) {
  return <AuthContext.Provider value={{ session: session(role), refresh: () => {} }}>{children}</AuthContext.Provider>
}

function renderAuditRoute(role: string | null) {
  const router = createMemoryRouter([{
    element: <RequireRole allowed={canReadAuditTrail} />,
    children: [{ path: '/audit', element: <AuditTrailRoute /> }],
  }], { initialEntries: ['/audit'] })
  return renderToStaticMarkup(withSession(role, <RouterProvider router={router} />))
}

// The refused cases run first, so pageLoads.count still proves nobody before a PM or auditor loaded the page.
const refused = ['analyst', 'developer', 'pending', 'Auditor', 'PM', 'pm ', '', null]

describe('who can read the audit trail', () => {
  it('is PMs and auditors only', () => {
    expect(['pm', 'auditor'].every(canReadAuditTrail)).toBe(true)
    expect(refused.some(canReadAuditTrail)).toBe(false)
  })

  it.each(refused)('gives %j "Page not found", without loading the page or calling the API', role => {
    const markup = renderAuditRoute(role)
    expect(markup).toContain('Page not found')
    expect(markup).not.toContain('AUDIT PAGE')
    expect(markup).not.toMatch(/audit trail/i)
    expect(pageLoads.count).toBe(0)
    expect(api.GET).not.toHaveBeenCalled()
  })

  it.each(['pm', 'auditor'])('lets %s through to the lazily loaded page', role => {
    const markup = renderAuditRoute(role)
    expect(markup).not.toContain('Page not found')
    // First render shows the loading fallback while the chunk loads; once loaded, the page itself.
    expect(markup).toMatch(/Loading audit trail|AUDIT PAGE/)
  })
})

describe('role-based navigation', () => {
  function navbar(role: string | null) {
    return renderToStaticMarkup(withSession(role, <MemoryRouter><Navbar /></MemoryRouter>))
  }

  it.each(['analyst', 'developer', 'pm', 'auditor'])('shows internal links instead of reporting for %s', role => {
    const markup = navbar(role)
    expect(markup).toContain('Dashboard')
    expect(markup).toContain('href="/findings"')
    expect(markup).not.toContain('href="/reporting"')
  })

  it.each([null, 'pending', 'unknown'])('hides internal links for %j and reserves reporting for visitors', role => {
    const markup = navbar(role)
    expect(markup).not.toContain('Dashboard')
    expect(markup).not.toContain('href="/findings"')
    expect(markup.includes('href="/reporting"')).toBe(role === null)
  })

  it.each(['pm', 'auditor'])('appear in the navigation for %s', role => {
    expect(navbar(role)).toContain('href="/audit"')
  })

  it.each(refused)('are absent from the navigation for %j', role => {
    const markup = navbar(role)
    expect(markup).not.toContain('/audit')
    expect(markup).not.toContain('Audit trail')
  })

  const finding = {
    id: 44, title: 'SQL injection', description: 'd', affectedAsset: 'Portal', severity: 'critical',
    discoveryDate: '2026-11-20', status: 'new', source: 'internal', isOverdue: false, version: 1,
  }

  function detail(role: string) {
    return renderToStaticMarkup(<MemoryRouter><FindingDetailView finding={finding} users={[]}
      viewer={{ id: 3, role }} onSaved={() => {}} onReload={() => {}} /></MemoryRouter>)
  }

  it('offer "View history" on a finding only when allowed', () => {
    expect(detail('pm')).toContain('href="/audit?finding=44"')
    expect(detail('auditor')).toContain('href="/audit?finding=44"')
    expect(detail('analyst')).not.toContain('/audit')
    expect(detail('developer')).not.toContain('View history')
  })
})
