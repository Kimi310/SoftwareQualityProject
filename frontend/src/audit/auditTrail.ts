import { api } from '../api/client'
import type { components } from '../api/schema'

// Imported only by the lazily loaded AuditTrailPage, so other roles never download this module.

export type AuditEvent = components['schemas']['AuditEventView']
export type AuditIntegrity = components['schemas']['AuditIntegrityReport']

/** Every action the trail knows (Service.Audit.AuditActions), with how the page names it. */
export const auditActions = {
  finding_created: 'Finding created',
  finding_reported: 'Reported publicly',
  assignee_changed: 'Assignee changed',
  due_date_changed: 'Due date changed',
  attachment_added: 'Evidence attached',
  status_changed: 'Status changed',
  details_edited: 'Details edited',
  changed_outside_app: 'Changed outside the app',
} as const satisfies Record<string, string>

export type AuditAction = keyof typeof auditActions

export function isAuditAction(value: string | null | undefined): value is AuditAction {
  return value != null && Object.hasOwn(auditActions, value)
}

/** Events per page; matches IAuditRepository.PageSize on the API. */
export const auditPageSize = 50

/** The trail's filters as kept in the page URL. Days are yyyy-mm-dd in the user's time zone. */
export type AuditFilters = {
  finding?: number
  action?: AuditAction
  actor?: number
  from?: string
  to?: string
}

const dayPattern = /^\d{4}-\d{2}-\d{2}$/

function positiveId(value: string | null | undefined) {
  const id = Number(value)
  return Number.isInteger(id) && id >= 1 && id <= 2147483647 ? id : undefined
}

function validDay(value: string | null | undefined) {
  return value && dayPattern.test(value) && !Number.isNaN(new Date(`${value}T00:00:00`).getTime()) ? value : undefined
}

/** "44", "FND-0044" or "fnd-44" all mean finding 44. */
export function parseFindingReference(text: string | null | undefined) {
  const match = /^\s*(?:fnd-?)?0*(\d{1,10})\s*$/i.exec(text ?? '')
  return match ? positiveId(match[1]) : undefined
}

export function auditFiltersFromParams(params: URLSearchParams): AuditFilters {
  const action = params.get('action')
  return {
    finding: parseFindingReference(params.get('finding')),
    action: isAuditAction(action) ? action : undefined,
    actor: positiveId(params.get('actor')),
    from: validDay(params.get('from')),
    to: validDay(params.get('to')),
  }
}

/** The URL for a page of the trail; unset filters and page 1 are left out. */
export function auditFiltersToParams(filters: AuditFilters, page = 1) {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(filters))
    if (value !== undefined) params.set(key, String(value))
  if (page > 1) params.set('page', String(page))
  return params
}

export function hasAuditFilters(filters: AuditFilters) {
  return Object.values(filters).some(value => value !== undefined)
}

/** The start of a day in the user's time zone, as UTC. */
export function startOfDay(day: string) {
  return new Date(`${day}T00:00:00`).toISOString()
}

/** The last moment of a day in the user's time zone, as UTC. */
export function endOfDay(day: string) {
  return new Date(`${day}T23:59:59.999`).toISOString()
}

// Who may call these is decided by the router (RequireRole) and enforced by the API (ReadAuditTrail policy).

export async function loadAuditEvents(page: number, filters: AuditFilters, signal?: AbortSignal) {
  // openapi-fetch leaves undefined values out of the query string.
  const query = {
    page,
    findingId: filters.finding,
    action: filters.action,
    actorUserId: filters.actor,
    from: filters.from && startOfDay(filters.from),
    to: filters.to && endOfDay(filters.to),
  }
  const { data } = await api.GET('/audit-events', { params: { query }, signal })
  if (!data) throw new Error('The API returned no audit events.')
  return data
}

export async function verifyAuditTrail(signal?: AbortSignal) {
  const { data } = await api.GET('/audit-events/integrity', { signal })
  if (!data) throw new Error('The API returned no integrity report.')
  return data
}

/** One line of "what changed" for an event, ready to render as plain text. */
export type EventPart =
  | { kind: 'change'; field: string; from?: string; to?: string }
  | { kind: 'hashed'; field: string; from?: string; to?: string }
  | { kind: 'reason'; text: string }
  | { kind: 'attachment'; fileName: string; sizeBytes?: number; sha256?: string }
  | { kind: 'snapshot'; title?: string; severity?: string; asset?: string }
  | { kind: 'fields'; fields: string[] }

function text(value: unknown) {
  return typeof value === 'string' ? value : typeof value === 'number' ? String(value) : undefined
}

function record(value: unknown): Record<string, unknown> | undefined {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
    ? value as Record<string, unknown> : undefined
}

const fieldNames: Record<string, string> = {
  assignedToUserId: 'assignee', dueAt: 'due date',
}

export function fieldLabel(field: string) {
  return fieldNames[field] ?? field
}

/**
 * Turns an event's details into display parts. Details are read defensively: an unexpected shape is skipped rather
 * than breaking the page, and nothing is ever rendered as HTML.
 */
export function describeEvent(event: AuditEvent): EventPart[] {
  const details = record(event.details)
  if (!details) return []
  const parts: EventPart[] = []
  const changes = Array.isArray(details.changes) ? details.changes.map(record).filter(c => c !== undefined) : []

  if (event.action === 'changed_outside_app') {
    const fields = changes.map(change => text(change.field)).filter(field => field !== undefined)
    if (fields.length) parts.push({ kind: 'fields', fields: fields.map(fieldLabel) })
  } else {
    for (const change of changes) {
      const field = text(change.field)
      if (!field) continue
      const from = text(change.from)
      const to = text(change.to)
      const hashed = [from, to].some(value => value?.startsWith('sha256:'))
      parts.push({ kind: hashed ? 'hashed' : 'change', field: fieldLabel(field), from, to })
    }
  }

  const reason = text(details.reason)
  if (reason) parts.push({ kind: 'reason', text: reason })

  const attachment = record(details.attachment)
  const fileName = text(attachment?.fileName)
  if (attachment && fileName)
    parts.push({
      kind: 'attachment', fileName,
      sizeBytes: typeof attachment.sizeBytes === 'number' ? attachment.sizeBytes : undefined,
      sha256: text(attachment.sha256),
    })

  const finding = record(details.finding)
  if (finding)
    parts.push({ kind: 'snapshot', title: text(finding.title), severity: text(finding.severity), asset: text(finding.asset) })

  return parts
}

/** Who did it, in words: a user's name and role, "Public reporter", or the system and its database role. */
export function describeActor(event: AuditEvent) {
  if (event.actorType === 'public_reporter') return 'Public reporter'
  if (event.actorType === 'system') return event.actorName ? `System (${event.actorName})` : 'System'
  const role = event.actorRole === 'pm' ? 'PM' : event.actorRole
  return [event.actorName ?? `User ${event.actorUserId ?? '?'}`, role && `(${role})`].filter(Boolean).join(' ')
}
