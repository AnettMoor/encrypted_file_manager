import { useEffect, useRef, useState } from 'react'
import { filesApi } from '../api/files'
import { useAuth } from '../context/authContext'

function MainView() {
  const { logout } = useAuth()

  const [files, setFiles] = useState<string[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  const [uploading, setUploading] = useState(false)
  const [uploadError, setUploadError] = useState<string | null>(null)
  const [uploadSuccess, setUploadSuccess] = useState(false)

  const [deleting, setDeleting] = useState<string | null>(null)

  const fileInputRef = useRef<HTMLInputElement>(null)

  async function fetchFiles() {
    setLoading(true)
    setError(null)
    try {
      const data = await filesApi.getFiles()
      setFiles(data)
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to load files')
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    fetchFiles()
  }, [])

  async function handleUpload(e: React.FormEvent) {
    e.preventDefault()
    const file = fileInputRef.current?.files?.[0]
    if (!file) return

    setUploading(true)
    setUploadError(null)
    setUploadSuccess(false)
    try {
      await filesApi.uploadFile(file)
      setUploadSuccess(true)
      if (fileInputRef.current) fileInputRef.current.value = ''
      await fetchFiles()
    } catch (err: unknown) {
      setUploadError(err instanceof Error ? err.message : 'Upload failed')
    } finally {
      setUploading(false)
    }
  }

  async function handleDelete(filename: string) {
    if (!confirm(`Delete "${filename}"?`)) return
    setDeleting(filename)
    try {
      await filesApi.deleteFile(filename)
      setFiles(prev => prev.filter(f => f !== filename))
    } catch (err: unknown) {
      alert(err instanceof Error ? err.message : 'Delete failed')
    } finally {
      setDeleting(null)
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
          <input
            ref={fileInputRef}
            type="file"
            required
            style={{ flex: 1, minWidth: '200px' }}
          />
          <button type="submit" disabled={uploading} style={btnStyle('primary')}>
            {uploading ? 'Uploading…' : 'Upload'}
          </button>
        </form>
        {uploadError  && <p style={{ color: 'red',   marginTop: '0.5rem' }}>{uploadError}</p>}
        {uploadSuccess && <p style={{ color: 'green', marginTop: '0.5rem' }}>File uploaded successfully.</p>}
      </section>

      {/*  File list  */}
      <section>
        <h3 style={{ margin: '0 0 0.75rem' }}>Files</h3>

        {loading && <p>Loading…</p>}
        {error   && <p style={{ color: 'red' }}>{error}</p>}

        {!loading && !error && files.length === 0 && (
          <p style={{ color: 'var(--text)' }}>No files yet. Upload one above.</p>
        )}

        {!loading && !error && files.length > 0 && (
          <table style={{ width: '100%', borderCollapse: 'collapse' }}>
            <thead>
              <tr style={{ borderBottom: '1px solid var(--border)' }}>
                <th style={thStyle}>File name</th>
                <th style={{ ...thStyle, width: '90px', textAlign: 'right' }}>Action</th>
              </tr>
            </thead>
            <tbody>
              {files.map(filename => (
                <tr key={filename} style={{ borderBottom: '1px solid var(--border)' }}>
                  <td style={tdStyle}>{filename}</td>
                  <td style={{ ...tdStyle, textAlign: 'right' }}>
                    <button
                      onClick={() => handleDelete(filename)}
                      disabled={deleting === filename}
                      style={btnStyle('danger')}
                    >
                      {deleting === filename ? '…' : 'Delete'}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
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
    padding: '0.4rem 0.9rem',
    border: 'none',
    borderRadius: '4px',
    cursor: 'pointer',
    fontSize: '0.9rem',
    fontFamily: 'inherit',
  }
  if (variant === 'primary')   return { ...base, background: '#38a169', color: '#fff' }
  if (variant === 'danger')    return { ...base, background: '#b91b1b', color: '#fff' }
  /* secondary */              return { ...base, background: 'var(--code-bg)', color: 'var(--text-h)' }
}

export default MainView
