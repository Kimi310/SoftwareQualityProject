import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { AuthContext, type SessionState } from '../auth/context'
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
  ])('shows the no-account message only for anonymous visitors ($status)', session => {
    const markup = renderToStaticMarkup(
      <AuthContext.Provider value={{ session, refresh: () => {} }}>
        <ReportingPage />
      </AuthContext.Provider>,
    )

    expect(markup.includes('No account needed.')).toBe(session.status === 'anonymous')
    expect(markup).toContain('No public disclosure.')
    expect(markup).toContain('Your report is saved for review, not published.')
  })
})
