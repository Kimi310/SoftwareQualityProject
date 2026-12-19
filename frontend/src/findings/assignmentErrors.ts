import { ApiError } from '../api/client'

export type ChangeErrors = { fields: Record<string, string>; form?: string; conflict?: boolean }

/**
 * Turns a failed assignment, status change or edit into messages. Field errors are keyed by the request field in
 * lower case ("reason", "title", "affectedasset", "dueat"), whatever casing or "$." prefix the API used.
 */
export function changeErrors(failure: unknown, what: string): ChangeErrors {
  const formError = (form: string, conflict?: boolean) => ({ fields: {}, form, conflict })

  if (!(failure instanceof ApiError)) return formError(`Could not save the ${what}. Please try again.`)
  switch (failure.status) {
    case 400: return validationErrors(failure)
    case 401: return formError('Your session has expired. Please sign in again.')
    case 403: return formError(`You are not allowed to change the ${what} of this finding.`)
    case 404: return formError('This finding no longer exists.')
    case 409: return formError('Someone else changed this finding. Reload it to see their change, then try again.', true)
    case 413: return formError('That is too much text to save.')
    default: return formError(`Could not save the ${what}. Please try again.`)
  }
}

function validationErrors(failure: ApiError): ChangeErrors {
  const fields: Record<string, string> = {}
  let form: string | undefined
  for (const [field, messages] of Object.entries(failure.validationErrors)) {
    const key = field.replace(/^\$\./, '').toLowerCase()
    if (key) fields[key] = messages[0]
    else form = messages[0]
  }
  if (!form && Object.keys(fields).length === 0) form = failure.message
  return { fields, form }
}

export type AssignmentErrors = { assignee?: string; dueAt?: string; form?: string; conflict?: boolean }

/** The same as changeErrors, with the two assignment fields picked out for the assignment form. */
export function saveErrors(failure: unknown): AssignmentErrors {
  const { fields: { assignedtouserid, dueat, ...others }, form, conflict } = changeErrors(failure, 'assignment')
  return {
    assignee: assignedtouserid,
    dueAt: dueat,
    // A validation error for any other field has nowhere else to go, so it is shown on the form.
    form: form ?? Object.values(others)[0],
    conflict,
  }
}
