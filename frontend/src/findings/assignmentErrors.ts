import { ApiError } from '../api/client'

export type AssignmentErrors = { assignee?: string; dueAt?: string; form?: string; conflict?: boolean }

/** Turns a failed assignment save into messages for the assignee field, the due-date field or the form. */
export function saveErrors(failure: unknown): AssignmentErrors {
  if (!(failure instanceof ApiError)) return { form: 'Could not save the assignment. Please try again.' }
  if (failure.status === 409)
    return { form: 'Someone else changed this finding. Reload it to see their change, then try again.', conflict: true }
  if (failure.status === 403) return { form: 'You do not have permission to assign findings.' }
  if (failure.status === 401) return { form: 'Your session has expired. Please sign in again.' }
  if (failure.status === 404) return { form: 'This finding no longer exists.' }
  if (failure.status === 400) {
    const errors: AssignmentErrors = {}
    for (const [field, messages] of Object.entries(failure.validationErrors)) {
      const key = field.toLowerCase()
      if (key.includes('assigned')) errors.assignee = messages[0]
      else if (key.includes('due')) errors.dueAt = messages[0]
      else errors.form = messages[0]
    }
    if (!errors.assignee && !errors.dueAt && !errors.form) errors.form = failure.message
    return errors
  }
  return { form: 'Could not save the assignment. Please try again.' }
}

export type ChangeErrors = { fields: Record<string, string>; form?: string; conflict?: boolean }

/**
 * Turns a failed status change or edit into messages. Field errors are keyed by the request field in lower case
 * ("reason", "title", "affectedasset"), whatever casing or "$." prefix the API used.
 */
export function changeErrors(failure: unknown, what: string): ChangeErrors {
  const fallback = { fields: {}, form: `Could not save the ${what}. Please try again.` }
  if (!(failure instanceof ApiError)) return fallback
  if (failure.status === 409)
    return { fields: {}, form: 'Someone else changed this finding. Reload it to see their change, then try again.', conflict: true }
  if (failure.status === 403) return { fields: {}, form: `You are not allowed to change the ${what} of this finding.` }
  if (failure.status === 401) return { fields: {}, form: 'Your session has expired. Please sign in again.' }
  if (failure.status === 404) return { fields: {}, form: 'This finding no longer exists.' }
  if (failure.status === 413) return { fields: {}, form: 'That is too much text to save.' }
  if (failure.status === 400) {
    const fields: Record<string, string> = {}
    let form: string | undefined
    for (const [field, messages] of Object.entries(failure.validationErrors)) {
      const key = field.replace(/^\$\./, '').toLowerCase()
      if (key) fields[key] = messages[0]
      else form = messages[0]
    }
    if (!form && Object.keys(fields).length === 0) form = failure.message
    return { fields, ...(form && { form }) }
  }
  return fallback
}
