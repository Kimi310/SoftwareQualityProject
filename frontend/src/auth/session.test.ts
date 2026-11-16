import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, api } from '../api/client'
import { authUrl, loadSession, signOut } from './session'

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { GET: vi.fn() } }
})

afterEach(() => {
  vi.resetAllMocks()
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
})

describe('backend session initialization', () => {
  it('returns the current user without needing a browser JWT', async () => {
    const user = { id: 1, issuer: 'https://identity.example', subject: 'subject', role: 'pending' }
    vi.mocked(api.GET).mockResolvedValue({ data: user, response: new Response() })
    expect(await loadSession()).toEqual(user)
    expect(api.GET).toHaveBeenCalledWith('/auth/me', { signal: undefined })
  })

  it('treats 401 as an anonymous session', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(401))
    expect(await loadSession()).toBeNull()
  })

  it.each([403, 500])('surfaces HTTP %s rather than pretending the user is signed out', async status => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(status))
    await expect(loadSession()).rejects.toHaveProperty('status', status)
  })

  it('surfaces network failures', async () => {
    vi.mocked(api.GET).mockRejectedValue(new TypeError('Network unavailable'))
    await expect(loadSession()).rejects.toThrow('Network unavailable')
  })

  it('rejects an empty success response', async () => {
    vi.mocked(api.GET).mockResolvedValue({ response: new Response() })
    await expect(loadSession()).rejects.toThrow('no user information')
  })
})

describe('browser login and logout', () => {
  it('navigates to the configured backend, not a frontend route', () => {
    vi.stubEnv('VITE_API_URL', 'http://localhost:8080/')
    expect(authUrl('/auth/login')).toBe('http://localhost:8080/auth/login')
  })

  it('submits a CSRF-protected POST form for full Keycloak logout navigation', async () => {
    vi.stubEnv('VITE_API_URL', 'http://localhost:8080')
    vi.mocked(api.GET).mockResolvedValue({
      data: { requestToken: 'csrf-test' }, response: new Response(),
    })
    const form = { method: '', action: '', append: vi.fn(), submit: vi.fn() }
    const token = { type: '', name: '', value: '' }
    const append = vi.fn()
    vi.stubGlobal('document', {
      createElement: vi.fn((tag: string) => tag === 'form' ? form : token),
      body: { append },
    })
    await signOut()
    expect(form.method).toBe('POST')
    expect(form.action).toBe('http://localhost:8080/auth/logout')
    expect(token).toEqual({
      type: 'hidden', name: '__RequestVerificationToken', value: 'csrf-test',
    })
    expect(append).toHaveBeenCalledWith(form)
    expect(form.submit).toHaveBeenCalledOnce()
  })

  it('does not navigate if CSRF acquisition fails', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(500))
    const createElement = vi.fn()
    vi.stubGlobal('document', { createElement })
    await expect(signOut()).rejects.toHaveProperty('status', 500)
    expect(createElement).not.toHaveBeenCalled()
  })
})
