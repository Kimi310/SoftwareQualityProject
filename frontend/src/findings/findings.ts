import { api } from '../api/client'
import type { components } from '../api/schema'

export type FindingSummary = components['schemas']['FindingSummary']
export type CreateFinding = components['schemas']['CreateFindingRequest']
export type FindingSummaryStats = components['schemas']['FindingSummaryStats']

export function canCreateFinding(role?: string | null) {
  return role === 'analyst' || role === 'pm'
}

export function canViewFindings(role?: string | null) {
  return canCreateFinding(role) || role === 'developer' || role === 'auditor'
}

export async function createFinding(finding: CreateFinding) {
  const { data: csrf } = await api.GET('/auth/csrf', { signal: AbortSignal.timeout(10000) })
  if (!csrf) throw new Error('The API returned no request verification token.')
  const { data } = await api.POST('/findings', {
    body: {
      title: finding.title, description: finding.description,
      affectedAsset: finding.affectedAsset, severity: finding.severity,
    },
    headers: { 'X-CSRF-TOKEN': csrf.requestToken },
    signal: AbortSignal.timeout(15000),
  })
  if (!data) throw new Error('The API returned no created finding.')
}

export async function loadFindings(page: number, signal?: AbortSignal) {
  const { data } = await api.GET('/findings', { params: { query: { page } }, signal })
  if (!data) throw new Error('The API returned no findings list.')
  return data
}

export async function loadDashboardSummary(signal?: AbortSignal) {
  const { data } = await api.GET('/findings/summary', { signal: signal ?? AbortSignal.timeout(10000) })
  if (!data) throw new Error('The API returned no dashboard summary.')
  return data
}