import { api, ApiError } from '../api/client'
import type { components } from '../api/schema'

export type CurrentUser = components['schemas']['CurrentUserResponse']

export function authUrl(path: '/auth/login' | '/auth/logout') {
  return `${import.meta.env.VITE_API_URL.replace(/\/$/, '')}${path}`
}

export async function loadSession(signal?: AbortSignal): Promise<CurrentUser | null> {
  try {
    const { data } = await api.GET('/auth/me', { signal })
    if (!data) throw new Error('The API returned no user information.')
    return data
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null
    throw error
  }
}

export async function signOut() {
  const { data } = await api.GET('/auth/csrf', { signal: AbortSignal.timeout(10000) })
  if (!data) throw new Error('The API returned no logout verification token.')
  const form = document.createElement('form')
  form.method = 'POST'
  form.action = authUrl('/auth/logout')
  const token = document.createElement('input')
  token.type = 'hidden'
  token.name = '__RequestVerificationToken'
  token.value = data.requestToken
  form.append(token)
  document.body.append(form)
  form.submit()
}
