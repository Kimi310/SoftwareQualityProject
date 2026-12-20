import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import type { FindingFilters } from '../findings/findings'
import { FindingFilterBar } from './FindingFilterBar'

const owners = [{ id: 3, displayName: 'Alex Analyst' }, { id: 7, displayName: 'Dana Developer' }]

function render(filters: FindingFilters, assignees = owners) {
  return renderToStaticMarkup(<FindingFilterBar filters={filters} assignees={assignees} onChange={() => {}} />)
}

describe('FindingFilterBar', () => {
  it('offers a control for each filter', () => {
    const markup = render({})
    for (const label of ['Title', 'Asset', 'Status', 'Severity', 'Owner', 'Open only'])
      expect(markup).toContain(`<span>${label}</span>`)
    for (const option of ['accepted risk', 'critical', 'Unassigned', 'Dana Developer'])
      expect(markup).toContain(`>${option}</option>`)
    expect(markup).not.toContain('Clear filters')
  })

  it('shows the active filters and a way to clear them', () => {
    const markup = render({ status: 'triaged', severity: 'high', assignee: '7', q: 'sql', asset: 'portal', open: true })
    expect(markup).toMatch(/<option value="triaged" selected="">/)
    expect(markup).toMatch(/<option value="high" selected="">/)
    expect(markup).toMatch(/<option value="7" selected="">Dana Developer/)
    expect(markup).toContain('value="sql"')
    expect(markup).toContain('value="portal"')
    expect(markup).toMatch(/type="checkbox" checked=""/)
    expect(markup).toContain('Clear filters')
  })

  it('keeps an owner from a shared link selectable even if they own nothing any more', () => {
    expect(render({ assignee: '42' }, [])).toMatch(/<option value="42" selected="">User #42<\/option>/)
  })

  it('limits the text boxes to what the API accepts', () => {
    expect(render({}).match(/maxLength="200"/g)).toHaveLength(2)
  })
})
