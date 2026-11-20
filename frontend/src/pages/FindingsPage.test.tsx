import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import { AuthContext } from '../auth/context'
import { FindingsPage } from './FindingsPage'

describe('FindingsPage', () => {
  it.each(['analyst', 'pm', 'developer', 'auditor'])('is a read-only register for %s', role => {
    const markup = renderToStaticMarkup(
      <AuthContext.Provider value={{
        session: {
          status: 'authenticated',
          user: {
            id: 1, issuer: 'https://identity.example.test', subject: 'reader',
            displayName: 'Reader', role,
          },
          error: null,
        },
        refresh: () => {},
      }}>
        <FindingsPage />
      </AuthContext.Provider>,
    )

    expect(markup).toContain('Vulnerability register')
    expect(markup).not.toContain('New finding')
    expect(markup).not.toContain('<form')
  })
})
