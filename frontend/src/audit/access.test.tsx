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

describe('who can read the audit trail', () => {
  it('is PMs and auditors only, matched exactly', () => {
    expect(['pm', 'auditor'].every(canReadAuditTrail)).toBe(true)
    expect(['analyst', 'developer', 'pending', 'PM', 'pm ', '', null].some(canReadAuditTrail)).toBe(false)
  })

  // Runs before the allowed case, so pageLoads.count proves the page code was never loaded for a refused user.
  it('gives other roles "Page not found", without loading the page or calling the API', () => {
    const markup = renderAuditRoute('analyst')
    expect(markup).toContain('Page not found')
    expect(markup).not.toMatch(/audit trail/i)
    expect(pageLoads.count).toBe(0)
    expect(api.GET).not.toHaveBeenCalled()
  })

  it('lets a PM through to the lazily loaded page', () => {
    const markup = renderAuditRoute('pm')
    expect(markup).not.toContain('Page not found')
    // First render shows the loading fallback while the chunk loads; once loaded, the page itself.
    expect(markup).toMatch(/Loading audit trail|AUDIT PAGE/)
  })
})

describe('links to the audit trail', () => {
  function navbar(role: string | null) {
    return renderToStaticMarkup(withSession(role, <MemoryRouter><Navbar /></MemoryRouter>))
  }

  it('appear in the navigation only for roles that can read it', () => {
    expect(navbar('auditor')).toContain('href="/audit"')
    expect(navbar('analyst')).not.toContain('/audit')
  })

  const finding = {
    id: 44, title: 'SQL injection', description: 'd', affectedAsset: 'Portal', severity: 'critical',
    discoveryDate: '2026-11-20', status: 'new', source: 'internal', isOverdue: false, version: 1,
  }

  function detail(canReadHistory: boolean) {
    return renderToStaticMarkup(<MemoryRouter><FindingDetailView finding={finding} users={[]} canAssign={false}
      canReadHistory={canReadHistory} onSaved={() => {}} onReload={() => {}} /></MemoryRouter>)
  }

  it('offer "View history" on a finding only when allowed', () => {
    expect(detail(true)).toContain('href="/audit?finding=44"')
    expect(detail(false)).not.toContain('/audit')
    expect(detail(false)).not.toContain('View history')
  })
})
