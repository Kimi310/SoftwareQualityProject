import createClient, { type Middleware } from 'openapi-fetch'
import type { paths } from './schema'

// match ProblemDetails with GlobalExceptionHandler return
export interface ProblemDetails {
  status?: number
  title?: string
  detail?: string
  instance?: string
}

export class ApiError extends Error {
  status: number
  problem?: ProblemDetails
  constructor(status: number, problem?: ProblemDetails) {
    super(problem?.title ?? `Request failed with status ${status}`)
    this.status = status
    this.problem = problem
  }
}

const errorMiddleware: Middleware = {
  async onResponse({ response }) {
    if (!response.ok) {
      const problem = await response.clone().json().catch(() => undefined)
      throw new ApiError(response.status, problem)
    }
  },
  // Later: add an onRequest hook to attach the auth token
}

export const api = createClient<paths>({
  baseUrl: import.meta.env.VITE_API_URL,
})
api.use(errorMiddleware)
