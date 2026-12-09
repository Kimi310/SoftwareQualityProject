import { api } from '../api/client'
import type { components } from '../api/schema'

export type FindingSummary = components['schemas']['FindingSummary']
export type FindingDetail = components['schemas']['FindingDetail']
export type AssignableUser = components['schemas']['AssignableUser']
export type CreateFinding = components['schemas']['CreateFindingRequest']
export type FindingSummaryStats = components['schemas']['FindingSummaryStats']

/** Mirrors FindingStatuses.Closed on the backend: closed findings are never open or overdue. */
export const closedStatuses = ['remediated', 'accepted risk'] as const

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

export function isOpen(finding: Pick<FindingSummary, 'status'>) {
  return !(closedStatuses as readonly string[]).includes(finding.status ?? '')
}

export function visibleFindings<T extends Pick<FindingSummary, 'status'>>(findings: T[], openOnly: boolean) {
  return openOnly ? findings.filter(isOpen) : findings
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

export async function loadFindings(page: number, signal?: AbortSignal) {
  const { data } = await api.GET('/findings', { params: { query: { page } }, signal })
  if (!data) throw new Error('The API returned no findings list.')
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

export async function loadDashboardSummary(signal?: AbortSignal) {
  const { data } = await api.GET('/findings/summary', { signal: signal ?? AbortSignal.timeout(10000) })
  if (!data) throw new Error('The API returned no dashboard summary.')
  return data
}
