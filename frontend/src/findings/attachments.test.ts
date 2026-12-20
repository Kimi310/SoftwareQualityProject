import type { FetchOptions } from 'openapi-fetch'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError } from '../api/client'
import type { operations } from '../api/schema'
import { canUploadAttachment } from './findings'
import {
  downloadAttachment, downloadErrorMessage, formatBytes, loadAttachments,
  precheckAttachment, uploadAttachment, uploadErrorMessage,
} from './attachments'

vi.mock('../api/client', async importOriginal => {
  const original = await importOriginal<typeof import('../api/client')>()
  return { ...original, api: { GET: vi.fn(), POST: vi.fn(), PATCH: vi.fn() } }
})

const stored = {
  id: 4, fileName: 'scan.txt', contentType: 'text/plain; charset=utf-8', sizeBytes: 12, sha256: 'a'.repeat(64),
  uploadedByName: 'Ada Analyst', createdAt: '2026-12-09T10:00:00Z',
}

afterEach(() => {
  vi.resetAllMocks()
  vi.unstubAllGlobals()
})

describe('attachment permissions', () => {
  it.each([
    ['analyst', true], ['developer', true], ['pm', true], ['auditor', false], ['pending', false], [undefined, false],
  ] as const)('lets %s upload: %s', (role, expected) => {
    expect(canUploadAttachment(role)).toBe(expected)
  })
})

describe('attachment pre-check', () => {
  it.each(['shot.png', 'SHOT.JPG', 'photo.jpeg', 'report.pdf', 'nmap.txt', 'zap.json', 'scan.nessus', 'run.sarif'])(
    'accepts %s', name => {
      expect(precheckAttachment({ name, size: 100 })).toBeUndefined()
    })

  it.each(['page.html', 'image.svg', 'evidence.zip', 'tool.exe', 'noextension', 'scan.txt.exe'])('refuses %s', name => {
    expect(precheckAttachment({ name, size: 100 })).toMatch(/not allowed/)
  })

  it('refuses empty files but leaves the configured upper limit to the API', () => {
    expect(precheckAttachment({ name: 'a.txt', size: 0 })).toMatch(/empty/)
    expect(precheckAttachment({ name: 'a.txt', size: 11 * 1024 * 1024 })).toBeUndefined()
  })

  it('formats sizes', () => {
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(2048)).toBe('2 KB')
    expect(formatBytes(1536)).toBe('1.5 KB')
    expect(formatBytes(3 * 1024 * 1024)).toBe('3 MB')
  })
})

describe('attachment requests', () => {
  it('lists a finding\'s attachments', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: [stored], response: new Response() })
    expect(await loadAttachments(7)).toEqual([stored])
    expect(api.GET).toHaveBeenCalledWith('/findings/{findingId}/attachments',
      { params: { path: { findingId: 7 } }, signal: undefined })
  })

  it('uploads the file as multipart form data with a CSRF token', async () => {
    vi.mocked(api.GET).mockResolvedValue({ data: { requestToken: 'csrf' }, response: new Response() })
    vi.mocked(api.POST).mockResolvedValue({ data: stored, response: new Response() })
    const file = new File(['Nmap report'], 'scan.txt', { type: 'text/plain' })

    expect(await uploadAttachment(7, file)).toEqual(stored)
    const [path, options]: [string, FetchOptions<operations['UploadFindingAttachment']>] =
      vi.mocked(api.POST).mock.calls[0]
    expect(path).toBe('/findings/{findingId}/attachments')
    expect(options.params).toEqual({ path: { findingId: 7 } })
    expect(options.headers).toEqual({ 'X-CSRF-TOKEN': 'csrf' })
    const form = options.bodySerializer?.(options.body)
    expect.assert(form instanceof FormData)
    const part = form.get('file')
    expect.assert(part instanceof File)
    expect(part.name).toBe('scan.txt')
    expect(await part.text()).toBe('Nmap report')
  })

  it('does not upload when the CSRF token cannot be fetched', async () => {
    vi.mocked(api.GET).mockRejectedValue(new ApiError(401))
    await expect(uploadAttachment(7, new File(['x'], 'a.txt'))).rejects.toHaveProperty('status', 401)
    expect(api.POST).not.toHaveBeenCalled()
  })

  it('downloads the file as a blob without opening it', async () => {
    const blob = new Blob(['Nmap report'])
    vi.mocked(api.GET).mockResolvedValue({ data: blob, response: new Response() })
    const createObjectURL = vi.fn(() => 'blob:evidence')
    const revokeObjectURL = vi.fn()
    vi.stubGlobal('URL', { createObjectURL, revokeObjectURL })
    const link = { href: '', download: '', rel: '', click: vi.fn() }
    vi.stubGlobal('document', { createElement: vi.fn(() => link) })
    vi.useFakeTimers()

    await downloadAttachment(7, stored)
    vi.runAllTimers()
    vi.useRealTimers()

    expect(api.GET).toHaveBeenCalledWith('/findings/{findingId}/attachments/{attachmentId}', {
      params: { path: { findingId: 7, attachmentId: 4 } }, parseAs: 'blob', signal: expect.any(AbortSignal),
    })
    expect(createObjectURL).toHaveBeenCalledWith(blob)
    expect(link).toMatchObject({ href: 'blob:evidence', download: 'scan.txt' })
    expect(link.click).toHaveBeenCalledOnce()
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:evidence')
  })
})

describe('attachment error messages', () => {
  it.each([
    [413, { title: 'The file is too large.', detail: 'Files can be at most 3 MB.' }, 'Files can be at most 3 MB.'],
    [415, { title: 'The file content does not match its type.', detail: 'Bytes differ.' },
      'The file content does not match its type. Bytes differ.'],
    [400, { title: 'Invalid CSRF token.' }, 'Your session needs refreshing. Reload the page and try again.'],
    [400, { title: 'A finding can hold at most 20 attachments.' }, 'A finding can hold at most 20 attachments.'],
    [401, undefined, 'Your session has expired. Please sign in again.'],
    [403, undefined, 'You do not have permission to add evidence, or your account is inactive.'],
    [404, undefined, 'This finding no longer exists.'],
  ] as const)('explains a %i upload failure', (status, problem, message) => {
    expect(uploadErrorMessage(new ApiError(status, problem ? { status, ...problem } : undefined))).toBe(message)
  })

  it('falls back for unknown failures', () => {
    expect(uploadErrorMessage(new Error('network'))).toBe('Could not upload the file. Please try again.')
    expect(downloadErrorMessage(new ApiError(404))).toBe('This file no longer exists.')
    expect(downloadErrorMessage(new ApiError(500))).toBe('Could not download the file. Please try again.')
  })
})
