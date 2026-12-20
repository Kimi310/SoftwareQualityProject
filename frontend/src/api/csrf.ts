import { api } from './client'

/** Fetches a fresh anti-forgery token. Every request that changes data must send it as the X-CSRF-TOKEN header. */
export async function requestToken() {
  const { data } = await api.GET('/auth/csrf', { signal: AbortSignal.timeout(10000) })
  if (!data) throw new Error('The API returned no request verification token.')
  return data.requestToken
}

/** Options for a PATCH/POST that changes data: the CSRF header plus a 15 second timeout. */
export async function writeOptions() {
  return {
    headers: { 'X-CSRF-TOKEN': await requestToken() },
    signal: AbortSignal.timeout(15000),
  }
}
