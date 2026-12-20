import { renderToStaticMarkup } from 'react-dom/server'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import { AuthContext, type SessionState } from '../auth/context'
import { SessionRoute } from '../auth/SessionRoute'
import { ReportingPage } from './ReportingPage'

describe('ReportingPage account messaging', () => {
  const authenticated: SessionState = {
    status: 'authenticated',
    user: {
      id: 1, issuer: 'https://identity.example.test', subject: 'reporter',
      displayName: 'Reporter', role: 'pm',
    },
    error: null,
  }

  it.each<SessionState>([
    authenticated,
    { status: 'anonymous', user: null, error: null },
    { status: 'loading', user: null, error: null },
    { status: 'error', user: null, error: 'Session unavailable' },
  ])('renders the public form only for anonymous visitors ($status)', session => {
    const markup = renderToStaticMarkup(
      <AuthContext.Provider value={{ session, refresh: () => {} }}>
        <MemoryRouter initialEntries={['/reporting']}>
          <Routes>
            <Route element={<SessionRoute access="anonymous" />}>
              <Route path="/reporting" element={<ReportingPage />} />
            </Route>
          </Routes>
        </MemoryRouter>
      </AuthContext.Provider>,
    )

    expect(markup.includes('<form')).toBe(session.status === 'anonymous')
    if (session.status === 'anonymous') {
      expect(markup).toContain('No account needed.')
      expect(markup).toContain('No public disclosure.')
      expect(markup).toContain('Your report is saved for review, not published.')
    }
  })
})
