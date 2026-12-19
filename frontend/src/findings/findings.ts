import { api } from '../api/client'
import type { components } from '../api/schema'

export type FindingSummary = components['schemas']['FindingSummary']
export type FindingDetail = components['schemas']['FindingDetail']
export type AssignableUser = components['schemas']['AssignableUser']
export type FindingAssignee = components['schemas']['FindingAssignee']
export type CreateFinding = components['schemas']['CreateFindingRequest']
export type FindingSummaryStats = components['schemas']['FindingSummaryStats']

/** Mirrors FindingStatuses.All on the backend (and its database constraint). */
export const openFindingStatuses = ['new', 'triaged', 'in progress'] as const
export const findingStatuses = [...openFindingStatuses, 'remediated', 'accepted risk'] as const
export const findingSeverities = ['critical', 'high', 'medium', 'low'] as const
export const unassigned = 'unassigned'
/** Mirrors the API's limit on text filters. */
export const maxFilterText = 200

/** FIND-05 list filters, as kept in the page URL. Every filter set must match. */
export type FindingFilters = {
  status?: string
  severity?: string
  /** A user id, or "unassigned". */
  assignee?: string
  asset?: string
  /** Text in the title. */
  q?: string
  open?: boolean
  /** Only open findings whose due date has passed (decided by the API, the same rule as the dashboard). */
  overdue?: boolean
}

export function canCreateFinding(role?: string | null) {
  return role === 'analyst' || role === 'pm'
}

export function canViewFindings(role?: string | null) {
  return canCreateFinding(role) || role === 'developer' || role === 'auditor'
}

/** FIND-04: Analysts and PMs assign findings and set due dates (the AssignFinding policy). */
export function canAssignFinding(role?: string | null) {
  return role === 'analyst' || role === 'pm'
}

/**
 * FIND-06: who may change a finding's status and details. Mirrors Service.Rules.FindingPermissions so controls are only
 * shown to people who can use them; the API decides. Analysts and PMs: any finding. Developers: only their own.
 */
export function canChangeFinding(role: string | null | undefined, userId: number | null | undefined,
  assignedToUserId: number | null | undefined) {
  if (role === 'analyst' || role === 'pm') return true
  return role === 'developer' && userId != null && userId === assignedToUserId
}

/** Accepting a risk closes a finding without fixing it, so only PMs may (separation of duties). */
export function canAcceptRisk(role?: string | null) {
  return role === 'pm'
}

export const maxReasonLength = 500

/** Closing a finding needs a reason, which goes into the audit trail. */
export function statusNeedsReason(status: string) {
  return status === 'remediated' || status === 'accepted risk'
}

function oneOf(value: string | null, allowed: readonly string[]) {
  return value !== null && allowed.includes(value) ? value : undefined
}

function text(value: string | null | undefined) {
  const trimmed = value?.trim().slice(0, maxFilterText)
  return trimmed ? trimmed : undefined
}

/** Reads filters from the URL, dropping values the API would reject so a hand-edited link still works. */
export function filtersFromParams(params: URLSearchParams): FindingFilters {
  const assignee = params.get('assignee')
  return {
    status: oneOf(params.get('status'), findingStatuses),
    severity: oneOf(params.get('severity'), findingSeverities),
    assignee: assignee === unassigned || /^[1-9]\d{0,9}$/.test(assignee ?? '') ? assignee! : undefined,
    asset: text(params.get('asset')),
    q: text(params.get('q')),
    open: params.get('open') === 'true' || undefined,
    overdue: params.get('overdue') === 'true' || undefined,
  }
}

export function pageFromParams(params: URLSearchParams) {
  const page = Number(params.get('page'))
  return Number.isInteger(page) && page >= 1 && page <= 1000000 ? page : 1
}

/** The URL for a page of filtered findings; empty filters and page 1 are left out. */
export function filtersToParams(filters: FindingFilters, page = 1) {
  const params = new URLSearchParams()
  for (const key of ['status', 'severity', 'assignee', 'asset', 'q'] as const) {
    const value = key === 'asset' || key === 'q' ? text(filters[key]) : filters[key]
    if (value) params.set(key, value)
  }
  if (filters.open) params.set('open', 'true')
  if (filters.overdue) params.set('overdue', 'true')
  if (page > 1) params.set('page', String(page))
  return params
}

export function hasFilters(filters: FindingFilters) {
  return filtersToParams(filters).size > 0
}

export function findingReference(id?: number) {
  return `FND-${String(id ?? 0).padStart(4, '0')}`
}

/**
 * A due date is picked as a calendar day; it means the end of that day in the user's own time zone.
 * The result is sent as UTC ("Z") so the API never has to guess an offset.
 */
export function dueDateToIso(day: string) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(day)
  if (!match) throw new Error('Choose a valid due date.')
  const [, year, month, date] = match.map(Number)
  return new Date(year, month - 1, date, 23, 59, 59).toISOString()
}

/** The calendar day (yyyy-mm-dd, local time) of a timestamp, for a date input or a table cell. */
/**
 * Whole days since the due date, for display only. Whether a finding is overdue at all is decided by the API
 * (FindingRules.GetSlaState), never here.
 */
export function daysOverdue(dueAt: string, now = new Date()) {
  return Math.max(0, Math.floor((now.getTime() - new Date(dueAt).getTime()) / 86_400_000))
}

export function isoToDay(iso?: string | null) {
  if (!iso) return ''
  const value = new Date(iso)
  const pad = (part: number) => String(part).padStart(2, '0')
  return `${value.getFullYear()}-${pad(value.getMonth() + 1)}-${pad(value.getDate())}`
}

/** Earliest day the due-date picker offers: today, or the discovery date if that is later. */
export function earliestDueDay(discoveryDate: string | undefined, today = new Date()) {
  const todayDay = isoToDay(today.toISOString())
  return discoveryDate && discoveryDate > todayDay ? discoveryDate : todayDay
}

async function requestToken() {
  const { data: csrf } = await api.GET('/auth/csrf', { signal: AbortSignal.timeout(10000) })
  if (!csrf) throw new Error('The API returned no request verification token.')
  return csrf.requestToken
}

export async function createFinding(finding: CreateFinding) {
  const token = await requestToken()
  const { data } = await api.POST('/findings', {
    body: {
      title: finding.title, description: finding.description,
      affectedAsset: finding.affectedAsset, severity: finding.severity,
    },
    headers: { 'X-CSRF-TOKEN': token },
    signal: AbortSignal.timeout(15000),
  })
  if (!data) throw new Error('The API returned no created finding.')
}

export async function loadFindings(page: number, filters: FindingFilters = {}, signal?: AbortSignal) {
  // Same clean-up as the URL: empty values are left out, so an unfiltered request is just { page }.
  const set = filtersFromParams(filtersToParams(filters))
  const query = Object.fromEntries(Object.entries({ page, ...set }).filter(([, value]) => value !== undefined))
  const { data } = await api.GET('/findings', { params: { query }, signal })
  if (!data) throw new Error('The API returned no findings list.')
  return data
}

export async function loadFindingAssignees(signal?: AbortSignal) {
  const { data } = await api.GET('/findings/assignees', { signal })
  if (!data) throw new Error('The API returned no finding owners.')
  return data
}

export async function getFinding(id: number, signal?: AbortSignal) {
  const { data } = await api.GET('/findings/{id}', { params: { path: { id } }, signal })
  if (!data) throw new Error('The API returned no finding.')
  return data
}

export async function loadAssignableUsers(signal?: AbortSignal) {
  const { data } = await api.GET('/users/assignable', { signal })
  if (!data) throw new Error('The API returned no assignable users.')
  return data
}

export type AssignmentChange = {
  /** Omit to keep the current assignee. */
  assignedToUserId?: number
  /** A yyyy-mm-dd day; omit to keep the current due date. */
  dueDay?: string
  /** The finding version this change was made against; a stale one is rejected with 409. */
  version: number
}

export async function updateAssignment(id: number, change: AssignmentChange) {
  const body = {
    ...(change.assignedToUserId !== undefined && { assignedToUserId: change.assignedToUserId }),
    ...(change.dueDay !== undefined && { dueAt: dueDateToIso(change.dueDay) }),
    version: change.version,
  }
  const token = await requestToken()
  const { data } = await api.PATCH('/findings/{id}/assignment', {
    params: { path: { id } },
    body,
    headers: { 'X-CSRF-TOKEN': token },
    signal: AbortSignal.timeout(15000),
  })
  if (!data) throw new Error('The API returned no updated finding.')
  return data
}

export type StatusChange = { status: string; reason?: string; version: number }

export async function updateStatus(id: number, change: StatusChange) {
  const reason = change.reason?.trim()
  const token = await requestToken()
  const { data } = await api.PATCH('/findings/{id}/status', {
    params: { path: { id } },
    body: { status: change.status, ...(reason && { reason }), version: change.version },
    headers: { 'X-CSRF-TOKEN': token },
    signal: AbortSignal.timeout(15000),
  })
  if (!data) throw new Error('The API returned no updated finding.')
  return data
}

/** Only the fields that changed; the rest are left out so the API keeps them. */
export type DetailsChange = {
  title?: string
  description?: string
  affectedAsset?: string
  severity?: string
  version: number
}

export async function updateDetails(id: number, change: DetailsChange) {
  const token = await requestToken()
  const { data } = await api.PATCH('/findings/{id}', {
    params: { path: { id } },
    body: change,
    headers: { 'X-CSRF-TOKEN': token },
    signal: AbortSignal.timeout(15000),
  })
  if (!data) throw new Error('The API returned no updated finding.')
  return data
}

export async function loadDashboardSummary(signal?: AbortSignal) {
  const { data } = await api.GET('/findings/summary', { signal: signal ?? AbortSignal.timeout(10000) })
  if (!data) throw new Error('The API returned no dashboard summary.')
  return data
}
