import createClient, { type Middleware } from 'openapi-fetch'
import type { components, paths } from './schema'

export type ProblemDetails = components['schemas']['ProblemDetails']

export class ApiError extends Error {
  status: number
  problem?: ProblemDetails
  validationErrors: Record<string, string[]>
  constructor(status: number, problem?: ProblemDetails, validationErrors: Record<string, string[]> = {}) {
    super(problem?.title || `Request failed with status ${status}`)
    this.name = 'ApiError'
    this.status = status
    this.problem = problem
    this.validationErrors = validationErrors
  }
}

const errorMiddleware: Middleware = {
  async onResponse({ response }) {
    if (!response.ok) {
      let problem: ProblemDetails | undefined
      const validationErrors: Record<string, string[]> = {}
      try {
        const body: unknown = await response.clone().json()
        if (typeof body === 'object' && body !== null) {
          if ('errors' in body && typeof body.errors === 'object' && body.errors !== null) {
            for (const [field, messages] of Object.entries(body.errors)) {
              if (Array.isArray(messages) && messages.every(message => typeof message === 'string'))
                validationErrors[field] = messages
            }
          }
          problem = {
            status: response.status,
            title: 'title' in body && typeof body.title === 'string' ? body.title : undefined,
            detail: 'detail' in body && typeof body.detail === 'string' ? body.detail : undefined,
            instance: 'instance' in body && typeof body.instance === 'string' ? body.instance : undefined,
          }
        }
      } catch (error) {
        // Empty or non-JSON error bodies still need to report the HTTP status.
        if (!(error instanceof SyntaxError)) throw error
      }
      throw new ApiError(response.status, problem, validationErrors)
    }
  },
}

export const api = createClient<paths>({
  baseUrl: import.meta.env.VITE_API_URL,
  credentials: 'include',
})
api.use(errorMiddleware)
