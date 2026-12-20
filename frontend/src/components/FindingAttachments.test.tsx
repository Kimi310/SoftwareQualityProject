import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it } from 'vitest'
import type { FindingAttachment } from '../findings/attachments'
import { FindingAttachmentsView } from './FindingAttachments'

const evidence: FindingAttachment[] = [{
  id: 4, fileName: 'nmap <scan>.txt', contentType: 'text/plain; charset=utf-8', sizeBytes: 2048,
  sha256: '0123456789abcdef'.repeat(4), uploadedByName: 'Ada Analyst', createdAt: '2026-12-09T10:00:00Z',
}]

function render(props: Partial<Parameters<typeof FindingAttachmentsView>[0]> = {}) {
  return renderToStaticMarkup(<FindingAttachmentsView findingId={7} attachments={evidence} loading={false} error=""
    canUpload onUploaded={() => {}} onRetry={() => {}} {...props} />)
}

describe('FindingAttachmentsView', () => {
  it('lists evidence with its details and a download button', () => {
    const markup = render()
    expect(markup).toContain('Evidence')
    // The name is shown as text, escaped, never as markup.
    expect(markup).toContain('nmap &lt;scan&gt;.txt')
    expect(markup).toContain('2 KB · Ada Analyst')
    expect(markup).toContain('SHA-256 0123456789ab…')
    expect(markup).toContain('aria-label="Download nmap &lt;scan&gt;.txt"')
  })

  it('offers an upload form limited to the allowed types', () => {
    const markup = render()
    expect(markup).toContain('Add evidence')
    expect(markup).toContain('type="file"')
    expect(markup).toContain('accept=".png,.jpg,.jpeg,.pdf,.txt,.log,.csv,.json,.sarif,.xml,.nessus"')
    expect(markup).not.toContain('up to 10 MB')
  })

  it('hides the upload form from read-only roles', () => {
    const markup = render({ canUpload: false })
    expect(markup).not.toContain('type="file"')
    expect(markup).toContain('Download')
  })

  it('shows the empty, loading and error states', () => {
    expect(render({ attachments: [] })).toContain('No evidence attached yet.')
    expect(render({ loading: true })).toContain('Loading evidence...')
    const failed = render({ error: 'Could not load the evidence for this finding.' })
    expect(failed).toContain('role="alert"')
    expect(failed).toContain('Retry')
  })
})
