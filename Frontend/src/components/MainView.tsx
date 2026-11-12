import { useEffect, useRef, useState } from 'react'
import { filesApi } from '../api/files'
import type { FileResponseDto } from '../types/file'

// Must match FilesController.MaxUploadBytes on the backend
const MAX_UPLOAD_BYTES = 25 * 1024 * 1024

// Must match FileNameValidator.MaxLength on the backend (longer search terms are rejected)
const MAX_SEARCH_LENGTH = 255

function MainView() {
  const [files, setFiles] = useState<FileResponseDto[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  const [uploading, setUploading] = useState(false)
  const [uploadError, setUploadError] = useState<string | null>(null)
  const [uploadSuccess, setUploadSuccess] = useState(false)

  const [deleting, setDeleting] = useState<string | null>(null) // stores the id being deleted
  const [downloading, setDownloading] = useState<string | null>(null) // stores the id being downloaded

  const [trash, setTrash] = useState<FileResponseDto[]>([])
  const [trashBusy, setTrashBusy] = useState<string | null>(null) // id being restored/purged, or 'all'

  // Track the selected file so we can show its name and offer a clear button
  const [selectedFile, setSelectedFile] = useState<File | null>(null)

  // Raw input value, and the debounced term that is actually sent to the server
  const [searchInput, setSearchInput] = useState('')
  const [searchTerm, setSearchTerm] = useState('')

  const fileInputRef = useRef<HTMLInputElement>(null)

  // Incremented per fetch so responses from superseded requests are ignored
  const latestRequest = useRef(0)

  async function fetchFiles(showLoading = true) {
    const requestId = ++latestRequest.current
    if (showLoading) setLoading(true)
    setError(null)
    try {
      const [data, deleted] = await Promise.all([filesApi.getFiles(searchTerm), filesApi.getDeletedFiles()])
      if (requestId !== latestRequest.current) return
      setFiles(data)
      setTrash(deleted)
    } catch (err: unknown) {
      if (requestId !== latestRequest.current) return
      setError(err instanceof Error ? err.message : 'Failed to load files')
    } finally {
      if (requestId === latestRequest.current) setLoading(false)
    }
  }

  useEffect(() => {
    const timer = setTimeout(() => setSearchTerm(searchInput.trim()), 300)
    return () => clearTimeout(timer)
  }, [searchInput])

  // loading starts out true, so the initial load still shows "Loading…";
  // later searches keep the current list visible until results arrive
  useEffect(() => {
    fetchFiles(false)
  }, [searchTerm])

  function handleFileChange(e: React.ChangeEvent<HTMLInputElement>) {
    setSelectedFile(e.target.files?.[0] ?? null)
    setUploadError(null)
    setUploadSuccess(false)
  }

  function handleClearFile() {
    setSelectedFile(null)
    if (fileInputRef.current) fileInputRef.current.value = ''
    setUploadError(null)
    setUploadSuccess(false)
  }

  async function handleUpload(e: React.FormEvent) {
    e.preventDefault()
    const file = selectedFile
    if (!file) return

    // Fail fast before sending; the server enforces the same limit
    if (file.size > MAX_UPLOAD_BYTES) {
      setUploadError(`File must be at most ${MAX_UPLOAD_BYTES / (1024 * 1024)} MB.`)
      return
    }

    setUploading(true)
    setUploadError(null)
    setUploadSuccess(false)
    try {
      await filesApi.uploadFile(file)
      setUploadSuccess(true)
      setSelectedFile(null)
      if (fileInputRef.current) fileInputRef.current.value = ''
      await fetchFiles()
    } catch (err: unknown) {
      setUploadError(err instanceof Error ? err.message : 'Upload failed')
    } finally {
      setUploading(false)
    }
  }

  async function handleDownload(id: string, fileName: string) {
    setDownloading(id)
    try {
      await filesApi.downloadFile(id, fileName)
    } catch (err: unknown) {
      alert(err instanceof Error ? err.message : 'Download failed')
    } finally {
      setDownloading(null)
    }
  }

  async function handleDelete(id: string, fileName: string) {
    if (!confirm(`Delete "${fileName}"?`)) return
    setDeleting(id)
    try {
      await filesApi.deleteFile(id)
      await fetchFiles()
    } catch (err: unknown) {
      alert(err instanceof Error ? err.message : 'Delete failed')
    } finally {
      setDeleting(null)
    }
  }

  async function handleRestore(id: string) {
    setTrashBusy(id)
    try {
      await filesApi.restoreFile(id)
      await fetchFiles()
    } catch (err: unknown) {
      alert(err instanceof Error ? err.message : 'Restore failed')
    } finally {
      setTrashBusy(null)
    }
  }

  async function handlePurge(id: string, fileName: string) {
    if (!confirm(`Permanently delete "${fileName}"? This cannot be undone.`)) return
    setTrashBusy(id)
    try {
      await filesApi.purgeFile(id)
      setTrash(prev => prev.filter(f => f.id !== id))
    } catch (err: unknown) {
      alert(err instanceof Error ? err.message : 'Permanent delete failed')
    } finally {
      setTrashBusy(null)
    }
  }

  async function handleEmptyTrash() {
    if (!confirm(`Permanently delete all ${trash.length} file(s) in the trash? This cannot be undone.`)) return
    setTrashBusy('all')
    try {
      await filesApi.emptyTrash()
      setTrash([])
    } catch (err: unknown) {
      alert(err instanceof Error ? err.message : 'Emptying the trash failed')
    } finally {
      setTrashBusy(null)
    }
  }

  return (
    <main style={{ padding: '2rem', maxWidth: '700px', margin: '0 auto', textAlign: 'left' }}>

      {/* Header row */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '2rem' }}>
        <h2 style={{ margin: 0 }}>My Encrypted Files</h2>
      </div>

      {/* Upload form */}
      <section style={{ marginBottom: '2rem', padding: '1rem', border: '1px solid var(--border)', borderRadius: '6px' }}>
        <h3 style={{ margin: '0 0 0.75rem' }}>Upload a file</h3>
        <form onSubmit={handleUpload} style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap', alignItems: 'center' }}>
          {/* Hidden native file input */}
          <input
            ref={fileInputRef}
            type="file"
            onChange={handleFileChange}
            style={{ display: 'none' }}
          />

          {/* Custom file picker area — fixed height so it doesn't grow when a file is chosen */}
          {selectedFile ? (
            <span style={{
              flex: 1,
              minWidth: '200px',
              boxSizing: 'border-box',
              height: '2rem',
              display: 'inline-flex',
              alignItems: 'center',
              gap: '0.4rem',
              padding: '0 0.6rem',
              border: '1px solid var(--border)',
              borderRadius: '4px',
              fontSize: '0.8rem',
              color: 'var(--text)',
              background: 'var(--code-bg)',
              overflow: 'hidden',
            }}>
              <span style={{ flex: 1, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                {selectedFile.name}
              </span>
              <button
                type="button"
                onClick={handleClearFile}
                title="Remove selected file"
                style={{
                  flexShrink: 0,
                  background: 'none',
                  border: 'none',
                  cursor: 'pointer',
                  color: '#b91b1b',
                  fontWeight: 700,
                  fontSize: '0.9rem',
                  lineHeight: 1,
                  padding: '0 2px',
                }}
              >
                ✕
              </button>
            </span>
          ) : (
            <button
              type="button"
              onClick={() => fileInputRef.current?.click()}
              style={{
                ...btnStyle('secondary'),
                flex: 1,
                minWidth: '200px',
                height: '2rem',
                boxSizing: 'border-box',
                textAlign: 'left',
              }}
            >
              Choose file…
            </button>
          )}

          <button type="submit" disabled={uploading || !selectedFile} style={btnStyle('primary')}>
            {uploading ? 'Uploading…' : 'Upload'}
          </button>
        </form>
        {uploadError  && <p style={{ color: 'red',   marginTop: '0.5rem' }}>{uploadError}</p>}
        {uploadSuccess && <p style={{ color: 'green', marginTop: '0.5rem' }}>File uploaded successfully.</p>}
      </section>

      {/*  File list  */}
      <section>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '0.5rem', marginBottom: '0.75rem', flexWrap: 'wrap' }}>
          <h3 style={{ margin: 0 }}>Files</h3>
          <input
            type="search"
            value={searchInput}
            onChange={e => setSearchInput(e.target.value)}
            placeholder="Search by name…"
            aria-label="Search files by name"
            maxLength={MAX_SEARCH_LENGTH}
            style={{
              flex: '0 1 240px',
              minWidth: '160px',
              boxSizing: 'border-box',
              height: '2rem',
              padding: '0 0.6rem',
              border: '1px solid var(--border)',
              borderRadius: '4px',
              fontSize: '0.8rem',
              fontFamily: 'inherit',
              color: 'var(--text-h)',
              background: 'var(--code-bg)',
            }}
          />
        </div>

        {loading && <p>Loading…</p>}
        {error   && <p style={{ color: 'red' }}>{error}</p>}

        {!loading && !error && files.length === 0 && (
          <p style={{ color: 'var(--text)' }}>
            {searchTerm ? `No files match "${searchTerm}".` : 'No files yet. Upload one above.'}
          </p>
        )}

        {!loading && !error && files.length > 0 && (
          <div style={{ maxHeight: '400px', overflowY: 'auto', border: '1px solid var(--border)', borderRadius: '6px' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse' }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--border)', position: 'sticky', top: 0, background: 'var(--bg, #fff)', zIndex: 1 }}>
                  <th style={thStyle}>File name</th>
                  <th style={{ ...thStyle, width: '1%', textAlign: 'right', whiteSpace: 'nowrap' }}>Actions</th>
                </tr>
              </thead>
              <tbody>
                {files.map(file => (
                  <tr key={file.id} style={{ borderBottom: '1px solid var(--border)' }}>
                    <td style={tdStyle}>{file.fileName}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', whiteSpace: 'nowrap' }}>
                      <span style={{ display: 'inline-flex', gap: '0.4rem' }}>
                        <button
                          onClick={() => handleDownload(file.id, file.fileName)}
                          disabled={downloading === file.id}
                          style={btnStyle('primary')}
                        >
                          {downloading === file.id ? '…' : 'Download'}
                        </button>
                        <button
                          onClick={() => handleDelete(file.id, file.fileName)}
                          disabled={deleting === file.id}
                          style={btnStyle('danger')}
                        >
                          {deleting === file.id ? '…' : 'Delete'}
                        </button>
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {/*  Trash  */}
      {!loading && !error && trash.length > 0 && (
        <section style={{ marginTop: '2rem' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '0.75rem' }}>
            <h3 style={{ margin: 0 }}>Trash</h3>
            <button onClick={handleEmptyTrash} disabled={trashBusy !== null} style={btnStyle('danger')}>
              {trashBusy === 'all' ? '…' : 'Empty trash'}
            </button>
          </div>
          <div style={{ maxHeight: '300px', overflowY: 'auto', border: '1px solid var(--border)', borderRadius: '6px' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse' }}>
              <tbody>
                {trash.map(file => (
                  <tr key={file.id} style={{ borderBottom: '1px solid var(--border)' }}>
                    <td style={tdStyle}>{file.fileName}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', whiteSpace: 'nowrap' }}>
                      <span style={{ display: 'inline-flex', gap: '0.4rem' }}>
                        <button
                          onClick={() => handleRestore(file.id)}
                          disabled={trashBusy !== null}
                          style={btnStyle('secondary')}
                        >
                          {trashBusy === file.id ? '…' : 'Restore'}
                        </button>
                        <button
                          onClick={() => handlePurge(file.id, file.fileName)}
                          disabled={trashBusy !== null}
                          style={btnStyle('danger')}
                        >
                          Delete permanently
                        </button>
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </main>
  )
}

// inline style helpers 

const thStyle: React.CSSProperties = {
  padding: '0.5rem 0.75rem',
  textAlign: 'left',
  fontWeight: 600,
  color: 'var(--text-h)',
}

const tdStyle: React.CSSProperties = {
  padding: '0.5rem 0.75rem',
  color: 'var(--text)',
  wordBreak: 'break-all',
}

function btnStyle(variant: 'primary' | 'secondary' | 'danger'): React.CSSProperties {
  const base: React.CSSProperties = {
    padding: '0.3rem 0.6rem',
    border: 'none',
    borderRadius: '4px',
    cursor: 'pointer',
    fontSize: '0.8rem',
    fontFamily: 'inherit',
    whiteSpace: 'nowrap',
  }
  if (variant === 'primary')   return { ...base, background: '#38a169', color: '#fff' }
  if (variant === 'danger')    return { ...base, background: '#b91b1b', color: '#fff' }
  /* secondary */              return { ...base, background: 'var(--code-bg)', color: 'var(--text-h)' }
}

export default MainView
