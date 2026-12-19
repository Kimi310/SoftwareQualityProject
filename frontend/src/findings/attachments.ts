import { api, ApiError } from '../api/client'
import { requestToken } from '../api/csrf'
import type { components } from '../api/schema'

export type FindingAttachment = components['schemas']['FindingAttachmentSummary']

/**
 * The server's allowlist (Service/Attachments/AttachmentTypes.cs). This copy only drives the file picker and gives
 * early feedback: the API checks the extension and the actual bytes again, and its answer is the one that counts.
 */
export const attachmentExtensions = ['.png', '.jpg', '.jpeg', '.pdf', '.txt', '.log', '.csv', '.json', '.sarif', '.xml', '.nessus'] as const
/** Matches the API's default Attachments:MaxFileSizeBytes. */
export const maxAttachmentBytes = 10 * 1024 * 1024

export const allowedFileTypes = 'PNG, JPEG, PDF or text scan output (.txt, .log, .csv, .json, .sarif, .xml, .nessus)'

/** A reason to refuse the file before uploading it, or undefined if it looks acceptable. */
export function precheckAttachment(file: Pick<File, 'name' | 'size'>): string | undefined {
  const dot = file.name.lastIndexOf('.')
  const extension = dot >= 0 ? file.name.slice(dot).toLowerCase() : ''
  if (!(attachmentExtensions as readonly string[]).includes(extension))
    return `This file type is not allowed. Attach ${allowedFileTypes}.`
  if (file.size === 0) return 'The file is empty.'
  if (file.size > maxAttachmentBytes) return `The file is too large. Files can be at most ${formatBytes(maxAttachmentBytes)}.`
  return undefined
}

/** "512 B", "1.5 KB", "3 MB": one decimal, dropped when it is zero. */
export function formatBytes(bytes: number) {
  const oneDecimal = (value: number) => value.toFixed(1).replace(/\.0$/, '')
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${oneDecimal(bytes / 1024)} KB`
  return `${oneDecimal(bytes / (1024 * 1024))} MB`
}

/** A long hash cut to its start, for display; the full value goes in a tooltip. */
export function shortHash(value: string | null | undefined, length = 12) {
  if (!value) return ''
  const bare = value.replace(/^sha256:/, '')
  return bare.length > length ? `${bare.slice(0, length)}…` : bare
}

export async function loadAttachments(findingId: number, signal?: AbortSignal) {
  const { data } = await api.GET('/findings/{findingId}/attachments', { params: { path: { findingId } }, signal })
  if (!data) throw new Error('The API returned no attachments.')
  return data
}

export async function uploadAttachment(findingId: number, file: File) {
  const token = await requestToken()
  const form = new FormData()
  form.append('file', file, file.name)
  const { data } = await api.POST('/findings/{findingId}/attachments', {
    params: { path: { findingId } },
    // The browser sets the multipart Content-Type with its boundary; the body goes out as built here.
    body: form as never,
    bodySerializer: body => body as unknown as FormData,
    headers: { 'X-CSRF-TOKEN': token },
    signal: AbortSignal.timeout(60000),
  })
  if (!data) throw new Error('The API returned no stored attachment.')
  return data
}

/**
 * Fetches the file with the session cookie and hands it to the browser as a download. The content is never
 * shown inside the app, so an uploaded file can't run script here.
 */
export async function downloadAttachment(findingId: number, attachment: FindingAttachment) {
  const { data } = await api.GET('/findings/{findingId}/attachments/{attachmentId}', {
    params: { path: { findingId, attachmentId: attachment.id! } },
    parseAs: 'blob',
    signal: AbortSignal.timeout(60000),
  })
  if (!data) throw new Error('The API returned no file.')
  const url = URL.createObjectURL(data as Blob)
  try {
    const link = document.createElement('a')
    link.href = url
    link.download = attachment.fileName ?? 'attachment'
    link.rel = 'noopener'
    link.click()
  } finally {
    // Revoked on the next tick, once the click has started the download.
    setTimeout(() => URL.revokeObjectURL(url), 0)
  }
}

/** Turns a failed upload into a message for the evidence panel. */
export function uploadErrorMessage(failure: unknown) {
  if (!(failure instanceof ApiError)) return 'Could not upload the file. Please try again.'
  switch (failure.status) {
    case 413: return failure.problem?.detail ?? 'The file is too large.'
    case 415: return failure.problem?.detail
      ? `${failure.problem.title ?? 'This file is not allowed.'} ${failure.problem.detail}`
      : failure.message
    case 400: return failure.message === 'Invalid CSRF token.'
      ? 'Your session needs refreshing. Reload the page and try again.'
      : failure.message
    case 401: return 'Your session has expired. Please sign in again.'
    case 403: return 'You do not have permission to add evidence, or your account is inactive.'
    case 404: return 'This finding no longer exists.'
    default: return 'Could not upload the file. Please try again.'
  }
}

export function downloadErrorMessage(failure: unknown) {
  if (failure instanceof ApiError) {
    if (failure.status === 404) return 'This file no longer exists.'
    if (failure.status === 403) return 'You do not have permission to download evidence.'
    if (failure.status === 401) return 'Your session has expired. Please sign in again.'
  }
  return 'Could not download the file. Please try again.'
}
