import { useState, type FormEvent } from 'react'
import {
  findingSeverities, findingStatuses, hasFilters, maxFilterText, unassigned,
  type FindingAssignee, type FindingFilters,
} from '../findings/findings'

type Props = {
  filters: FindingFilters
  assignees: FindingAssignee[]
  disabled?: boolean
  onChange: (filters: FindingFilters) => void
}

/**
 * Dropdowns and the checkbox apply at once; the two text boxes apply on Enter or "Search", so the list is
 * not reloaded on every keystroke. Remount it (key) when the URL changes to reset the text drafts.
 */
export function FindingFilterBar({ filters, assignees, disabled = false, onChange }: Props) {
  const [asset, setAsset] = useState(filters.asset ?? '')
  const [q, setQ] = useState(filters.q ?? '')
  const ownerListed = !filters.assignee || filters.assignee === unassigned
    || assignees.some(user => String(user.id) === filters.assignee)

  function submit(event: FormEvent) {
    event.preventDefault()
    onChange({ ...filters, asset, q })
  }

  function set<K extends keyof FindingFilters>(key: K, value: FindingFilters[K]) {
    onChange({ ...filters, asset, q, [key]: value || undefined })
  }

  return <form className="finding-filters" role="search" aria-label="Filter findings" onSubmit={submit}>
    <label>
      <span>Title</span>
      <input type="search" value={q} maxLength={maxFilterText} placeholder="Search titles" disabled={disabled}
        onChange={event => setQ(event.target.value)} />
    </label>
    <label>
      <span>Asset</span>
      <input type="search" value={asset} maxLength={maxFilterText} placeholder="Asset or component"
        disabled={disabled} onChange={event => setAsset(event.target.value)} />
    </label>
    <label>
      <span>Status</span>
      <select value={filters.status ?? ''} disabled={disabled} onChange={event => set('status', event.target.value)}>
        <option value="">Any status</option>
        {findingStatuses.map(status => <option key={status} value={status}>{status}</option>)}
      </select>
    </label>
    <label>
      <span>Severity</span>
      <select value={filters.severity ?? ''} disabled={disabled}
        onChange={event => set('severity', event.target.value)}>
        <option value="">Any severity</option>
        {findingSeverities.map(severity => <option key={severity} value={severity}>{severity}</option>)}
      </select>
    </label>
    <label>
      <span>Owner</span>
      <select value={filters.assignee ?? ''} disabled={disabled}
        onChange={event => set('assignee', event.target.value)}>
        <option value="">Anyone</option>
        <option value={unassigned}>Unassigned</option>
        {!ownerListed && <option value={filters.assignee}>User #{filters.assignee}</option>}
        {assignees.map(user => <option key={user.id} value={String(user.id)}>{user.displayName}</option>)}
      </select>
    </label>
    <label className="filter-check">
      <input type="checkbox" checked={!!filters.open} disabled={disabled}
        onChange={event => set('open', event.target.checked)} />
      <span>Open only</span>
    </label>
    <label className="filter-check">
      <input type="checkbox" checked={!!filters.overdue} disabled={disabled}
        onChange={event => set('overdue', event.target.checked)} />
      <span>Overdue only</span>
    </label>
    <div className="filter-actions">
      <button type="submit" disabled={disabled}>Search</button>
      {hasFilters(filters) && <button type="button" className="button-quiet" disabled={disabled}
        onClick={() => onChange({})}>Clear filters</button>}
    </div>
  </form>
}
