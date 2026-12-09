import { useEffect, useRef, useState, type FormEvent } from 'react'
import {
  attachmentExtensions, describeExtensions, downloadAttachment, downloadErrorMessage, formatBytes, loadAttachments,
  precheckAttachment, uploadAttachment, uploadErrorMessage, type FindingAttachment,
} from '../findings/attachments'
import { isoToDay } from '../findings/findings'
import { Icon } from './Icon'
import './FindingAttachments.css'

type Props = { findingId: number; canUpload: boolean }

/** The evidence panel on a finding: loads its attachments, offers downloads and (for some roles) uploads. */
export function FindingAttachments({ findingId, canUpload }: Props) {
  const [attachments, setAttachments] = useState<FindingAttachment[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [reloadKey, setReloadKey] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(10000)])
    loadAttachments(findingId, signal)
      .then(loaded => {
        if (controller.signal.aborted) return
        setAttachments(loaded)
        setError('')
        setLoading(false)
      })
      .catch(() => {
        if (controller.signal.aborted) return
        setError('Could not load the evidence for this finding.')
        setLoading(false)
      })
    return () => controller.abort()
  }, [findingId, reloadKey])

  return <FindingAttachmentsView findingId={findingId} attachments={attachments} loading={loading} error={error}
    canUpload={canUpload}
    onUploaded={added => setAttachments(current => [added, ...current])}
    onRetry={() => {
      setLoading(true)
      setReloadKey(value => value + 1)
    }} />
}

type ViewProps = {
  findingId: number
  attachments: FindingAttachment[]
  loading: boolean
  error: string
  canUpload: boolean
  onUploaded: (attachment: FindingAttachment) => void
  onRetry: () => void
}

export function FindingAttachmentsView(
  { findingId, attachments, loading, error, canUpload, onUploaded, onRetry }: ViewProps) {
  const [downloadError, setDownloadError] = useState('')
  const [downloading, setDownloading] = useState<number | null>(null)

  async function download(attachment: FindingAttachment) {
    setDownloadError('')
    setDownloading(attachment.id ?? null)
    try {
      await downloadAttachment(findingId, attachment)
    } catch (failure) {
      setDownloadError(downloadErrorMessage(failure))
    } finally {
      setDownloading(null)
    }
  }

  return <section className="panel finding-attachments" aria-labelledby="evidence-heading">
    <h2 id="evidence-heading"><Icon name="paperclip" size={16} />Evidence</h2>
    {loading ? <p className="empty-state" role="status">Loading evidence...</p>
      : error ? <div className="notice notice-error" role="alert">
        <p>{error}</p><button type="button" onClick={onRetry}>Retry</button>
      </div>
        : attachments.length === 0 ? <p className="attachments-empty">No evidence attached yet.</p>
          : <ul className="attachment-list">
            {attachments.map(attachment => <li key={attachment.id}>
              <div className="attachment-meta">
                <span className="attachment-name">{attachment.fileName}</span>
                <span className="attachment-details">
                  {formatBytes(attachment.sizeBytes ?? 0)} · {attachment.uploadedByName ?? 'Unknown user'}
                  {attachment.createdAt && <> · {isoToDay(attachment.createdAt)}</>}
                </span>
                <span className="attachment-hash" title="SHA-256 of the stored file">
                  SHA-256 {attachment.sha256?.slice(0, 12)}…
                </span>
              </div>
              <button type="button" className="attachment-download" disabled={downloading === attachment.id}
                aria-label={`Download ${attachment.fileName}`} onClick={() => download(attachment)}>
                <Icon name="download" size={16} />{downloading === attachment.id ? 'Downloading...' : 'Download'}
              </button>
            </li>)}
          </ul>}
    {downloadError && <div className="notice notice-error" role="alert"><p>{downloadError}</p></div>}
    {canUpload && <UploadForm findingId={findingId} onUploaded={onUploaded} />}
  </section>
}

function UploadForm({ findingId, onUploaded }: Pick<ViewProps, 'findingId' | 'onUploaded'>) {
  const input = useRef<HTMLInputElement>(null)
  const [file, setFile] = useState<File | null>(null)
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState('')
  const [uploaded, setUploaded] = useState('')

  function choose(chosen: File | null) {
    setFile(chosen)
    setUploaded('')
    setError(chosen ? precheckAttachment(chosen) ?? '' : '')
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!file) return setError('Choose a file first.')
    const problem = precheckAttachment(file)
    if (problem) return setError(problem)

    setUploading(true)
    setError('')
    try {
      const added = await uploadAttachment(findingId, file)
      onUploaded(added)
      setUploaded(`${added.fileName} was added.`)
      setFile(null)
      if (input.current) input.current.value = ''
    } catch (failure) {
      setError(uploadErrorMessage(failure))
    } finally {
      setUploading(false)
    }
  }

  return <form className="attachment-upload" onSubmit={submit} noValidate>
    <label htmlFor="attachment-file">Add evidence</label>
    <input id="attachment-file" ref={input} type="file" accept={attachmentExtensions.join(',')} disabled={uploading}
      aria-invalid={!!error} aria-describedby={error ? 'attachment-error' : 'attachment-hint'}
      onChange={event => choose(event.target.files?.[0] ?? null)} />
    {error
      ? <p className="field-error" id="attachment-error" role="alert">{error}</p>
      : <p className="field-hint" id="attachment-hint">{describeExtensions()}, up to 10 MB.</p>}
    {uploaded && <p className="notice notice-success" role="status"><Icon name="check" />{uploaded}</p>}
    <button className="button-primary" type="submit" disabled={uploading || !file || !!error}>
      {uploading ? 'Uploading...' : 'Upload'}
    </button>
  </form>
}
