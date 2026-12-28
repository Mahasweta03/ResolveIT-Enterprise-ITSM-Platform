import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import axios from 'axios'
import { Download, Plus, X } from 'lucide-react'
import { api, getUserTimezone } from './api'
import './admin.css'
import './knowledge.css'

type KnowledgeUser = { roles?: string[] }
type KnowledgeItem = {
  id: string; title: string; fileName: string; fileType: string; fileSize: number
  categoryId: string; category: string; departmentId: string | null; department: string | null
  accessLevel: string; uploadedAtUtc: string
  uploadedBy: string | null; approvalStatus: string | null; processingStatus: string | null; processingError: string | null
  indexingStatus: string | null; indexingError: string | null
}
type KnowledgeDetails = {
  document: KnowledgeItem; pageCount: number | null; metadata: string | null
  reviewedBy: string | null; reviewedAtUtc: string | null; reviewComment: string | null
  processedAtUtc: string | null; chunkCount: number; embeddedChunkCount: number
  embeddingModel: string | null; indexedAtUtc: string | null
  jobs: { id: string; jobStatus: string; queuedAtUtc: string; completedAtUtc: string | null; errorMessage: string | null }[]
}
type Chunk = { id: string; chunkIndex: number; chunkText: string; pageNumber: number | null; metadata: string | null }
type Category = { categoryId: string; categoryName: string; isActive: boolean }
type Department = { id: string; name: string; isActive: boolean }

const endpoint = '/api/knowledge/documents'
const pageSize = 20
const chunkPageSize = 5
// The API takes approval statuses by number, in this order.
const approvalStatuses = ['Draft', 'PendingApproval', 'Approved', 'Rejected', 'Archived']
const labels: Record<string, string> = {
  PendingApproval: 'Pending approval', AllEmployees: 'All employees', StaffOnly: 'IT staff only', DepartmentOnly: 'Department only',
  Processing: 'Processing', Completed: 'Text extracted',
}
const label = (value: string) => labels[value] ?? value
const nextActions: Record<string, { to: string; text: string }[]> = {
  Draft: [{ to: 'PendingApproval', text: 'Submit' }],
  PendingApproval: [{ to: 'Approved', text: 'Approve' }, { to: 'Rejected', text: 'Reject' }],
  Rejected: [{ to: 'PendingApproval', text: 'Resubmit' }],
  Approved: [{ to: 'Archived', text: 'Archive' }],
  Archived: [{ to: 'PendingApproval', text: 'Resubmit' }],
}
const isBusy = (item: KnowledgeItem) => item.processingStatus === 'Queued' || item.processingStatus === 'Processing' ||
  (item.processingStatus === 'Completed' && item.indexingStatus === 'Pending')
const formatDate = (value: string) => new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: getUserTimezone() }).format(new Date(value))
const formatSize = (bytes: number) => bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`
const errorMessage = (error: unknown, fallback: string) => {
  const message = axios.isAxiosError(error) && error.response?.data?.message
  return typeof message === 'string' ? message : fallback
}
function parseJson(value: string | null): Record<string, unknown> {
  try { return value ? JSON.parse(value) : {} } catch { return {} }
}

function StatusChip({ value }: { value: string }) {
  return <span className={`admin-chip kb-${value.toLowerCase()}`}>{label(value)}</span>
}

function IndexingNote({ item }: { item: KnowledgeItem }) {
  if (item.processingStatus !== 'Completed') return null
  const text = { Indexed: 'Indexed for search', Failed: 'Indexing failed' }[item.indexingStatus!] ?? 'Waiting to be indexed'
  return <><small className="kb-subtle">{text}</small>{item.indexingError && <small className="kb-error-text">{item.indexingError}</small>}</>
}

function KnowledgeModal({ title, wide, onClose, children }: { title: string; wide?: boolean; onClose: () => void; children: ReactNode }) {
  return <div className="admin-modal-backdrop"><section className={`admin-modal ${wide ? 'kb-modal-wide' : ''}`} role="dialog" aria-modal="true" aria-label={title}>
    <header><h3>{title}</h3><button type="button" onClick={onClose} aria-label="Close"><X size={18}/></button></header>
    {children}
  </section></div>
}

function UploadModal({ categories, departments, onClose, onUploaded }: {
  categories: Category[]; departments: Department[]; onClose: () => void; onUploaded: () => void
}) {
  const [file, setFile] = useState<File | null>(null)
  const [title, setTitle] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [departmentId, setDepartmentId] = useState('')
  const [accessLevel, setAccessLevel] = useState('StaffOnly')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const chooseFile = (chosen: File | null) => {
    setFile(chosen)
    if (chosen && !title) setTitle(chosen.name.replace(/\.[^.]+$/, '').slice(0, 200))
  }
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (!file) return
    if (file.size > 20 * 1024 * 1024) { setError('The file is larger than 20 MB.'); return }
    const form = new FormData()
    form.append('file', file)
    form.append('title', title.trim())
    form.append('categoryId', categoryId)
    form.append('accessLevel', accessLevel)
    if (departmentId) form.append('departmentId', departmentId)
    setSaving(true)
    setError('')
    try { await api.post(endpoint, form); onUploaded() }
    catch (requestError) { setError(errorMessage(requestError, 'The document could not be uploaded.')) }
    finally { setSaving(false) }
  }
  return <KnowledgeModal title="Upload Document" onClose={onClose}><form className="kb-form" onSubmit={submit}>
    {error && <p className="admin-error" role="alert">{error}</p>}
    <label>File<input type="file" required accept=".pdf,.docx,.txt" onChange={event => chooseFile(event.target.files?.[0] ?? null)}/><small>PDF, DOCX or TXT, up to 20 MB</small></label>
    <label>Title<input required minLength={3} maxLength={200} value={title} onChange={event => setTitle(event.target.value)}/></label>
    <label>Category<select required value={categoryId} onChange={event => setCategoryId(event.target.value)}>
      <option value="">Select a category</option>
      {categories.filter(item => item.isActive).map(item => <option key={item.categoryId} value={item.categoryId}>{item.categoryName}</option>)}
    </select></label>
    <label>Who can read it once approved<select value={accessLevel} onChange={event => setAccessLevel(event.target.value)}>
      {['StaffOnly', 'AllEmployees', 'DepartmentOnly'].map(value => <option key={value} value={value}>{label(value)}</option>)}
    </select></label>
    <label>Department<select required={accessLevel === 'DepartmentOnly'} value={departmentId} onChange={event => setDepartmentId(event.target.value)}>
      <option value="">{accessLevel === 'DepartmentOnly' ? 'Select a department' : 'None'}</option>
      {departments.filter(item => item.isActive).map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
    </select></label>
    <footer><button type="button" onClick={onClose}>Cancel</button><button className="primary" type="submit" disabled={saving}>{saving ? 'Uploading…' : 'Upload'}</button></footer>
  </form></KnowledgeModal>
}

function RejectModal({ item, onClose, onReject }: { item: KnowledgeItem; onClose: () => void; onReject: (comment: string) => void }) {
  const [comment, setComment] = useState('')
  return <KnowledgeModal title={`Reject "${item.title}"`} onClose={onClose}>
    <form className="kb-form" onSubmit={event => { event.preventDefault(); if (comment.trim()) onReject(comment.trim()) }}>
      <label>Reason<textarea required maxLength={1000} value={comment} onChange={event => setComment(event.target.value)}/></label>
      <footer><button type="button" onClick={onClose}>Cancel</button><button className="primary" type="submit">Reject</button></footer>
    </form>
  </KnowledgeModal>
}

function DetailsModal({ id, onClose }: { id: string; onClose: () => void }) {
  const [details, setDetails] = useState<KnowledgeDetails | null>(null)
  const [chunks, setChunks] = useState<Chunk[]>([])
  const [page, setPage] = useState(1)
  const [error, setError] = useState('')
  useEffect(() => {
    let active = true
    api.get<KnowledgeDetails>(`${endpoint}/${id}`)
      .then(({ data }) => { if (active) setDetails(data) })
      .catch(() => { if (active) setError('Document details could not be loaded.') })
    return () => { active = false }
  }, [id])
  useEffect(() => {
    let active = true
    api.get<{ items: Chunk[] }>(`${endpoint}/${id}/chunks`, { params: { page, pageSize: chunkPageSize } })
      .then(({ data }) => { if (active) setChunks(data.items) })
      .catch(() => { if (active) setError('Extracted text could not be loaded.') })
    return () => { active = false }
  }, [id, page])
  if (!details) return <KnowledgeModal title="Document Details" onClose={onClose}>{error ? <p className="admin-error" role="alert">{error}</p> : <p>Loading document…</p>}</KnowledgeModal>
  const item = details.document
  const metadata = parseJson(details.metadata)
  const chunkPages = Math.max(1, Math.ceil(details.chunkCount / chunkPageSize))
  const facts: [string, ReactNode][] = [
    ['File', `${item.fileName} (${item.fileType.toUpperCase()}, ${formatSize(item.fileSize)})`],
    ['Category', item.category],
    ['Department', item.department ?? '—'],
    ['Access', label(item.accessLevel)],
    ['Uploaded', `${formatDate(item.uploadedAtUtc)} by ${item.uploadedBy}`],
    ['Approval', <StatusChip key="approval" value={item.approvalStatus!}/>],
    ['Processing', <StatusChip key="processing" value={item.processingStatus!}/>],
    ['Pages', details.pageCount ?? '—'],
    ['Title in file', String(metadata.title ?? '—')],
    ['Author in file', String(metadata.author ?? '—')],
    ['Search index', `${details.embeddedChunkCount} of ${details.chunkCount} text sections`],
    ['Embedding model', details.embeddingModel ?? '—'],
    ['Indexed', details.indexedAtUtc ? formatDate(details.indexedAtUtc) : '—'],
  ]
  if (details.reviewedAtUtc) facts.push(['Reviewed', `${formatDate(details.reviewedAtUtc)} by ${details.reviewedBy}`])
  if (details.reviewComment) facts.push(['Review comment', details.reviewComment])
  return <KnowledgeModal title={item.title} wide onClose={onClose}>
    {error && <p className="admin-error" role="alert">{error}</p>}
    {item.processingError && <p className="admin-error" role="alert">{item.processingError}</p>}
    <dl className="kb-facts">{facts.map(([name, value]) => <div key={name}><dt>{name}</dt><dd>{value}</dd></div>)}</dl>
    <h4>Processing history</h4>
    <ul className="kb-jobs">{details.jobs.map(job => <li key={job.id}>{formatDate(job.queuedAtUtc)}: {job.jobStatus}{job.errorMessage ? `, ${job.errorMessage}` : ''}</li>)}</ul>
    <h4>Extracted text</h4>
    {chunks.length === 0 && <p>No text has been extracted yet.</p>}
    {chunks.map(chunk => {
      const section = parseJson(chunk.metadata).section
      return <article className="kb-chunk" key={chunk.id}>
        <strong>Section {chunk.chunkIndex + 1}{chunk.pageNumber ? ` · Page ${chunk.pageNumber}` : ''}{section ? ` · ${String(section)}` : ''}</strong>
        <p>{chunk.chunkText}</p>
      </article>
    })}
    {chunkPages > 1 && <div className="admin-pagination"><span>Page {page} of {chunkPages}</span>
      <button type="button" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</button>
      <button type="button" disabled={page >= chunkPages} onClick={() => setPage(page + 1)}>Next</button></div>}
  </KnowledgeModal>
}

export function KnowledgeBase({ user }: { user: KnowledgeUser }) {
  const isAdmin = (user.roles ?? []).some(role => role === 'Admin' || role === 'Administrator')
  const [items, setItems] = useState<KnowledgeItem[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [departmentId, setDepartmentId] = useState('')
  const [approvalStatus, setApprovalStatus] = useState('')
  const [categories, setCategories] = useState<Category[]>([])
  const [departments, setDepartments] = useState<Department[]>([])
  const [aiAvailable, setAiAvailable] = useState(true)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const [workingId, setWorkingId] = useState('')
  const [uploading, setUploading] = useState(false)
  const [rejecting, setRejecting] = useState<KnowledgeItem | null>(null)
  const [detailsId, setDetailsId] = useState('')

  const fetchPage = useCallback(() => api.get<{ items: KnowledgeItem[]; total: number }>(endpoint, { params: {
    page, pageSize, search: search.trim() || undefined, categoryId: categoryId || undefined,
    departmentId: departmentId || undefined, approvalStatus: approvalStatus || undefined,
  } }), [page, search, categoryId, departmentId, approvalStatus])
  const reload = useCallback(async () => {
    try { const { data } = await fetchPage(); setItems(data.items); setTotal(data.total) }
    catch { setError('Documents could not be loaded.') }
  }, [fetchPage])

  useEffect(() => {
    let active = true
    // Waits for typing to pause, and ignores answers to a search that has since changed.
    const timer = window.setTimeout(() => {
      fetchPage()
        .then(({ data }) => { if (active) { setItems(data.items); setTotal(data.total) } })
        .catch(() => { if (active) setError('Documents could not be loaded.') })
        .finally(() => { if (active) setLoading(false) })
    }, 250)
    return () => { active = false; window.clearTimeout(timer) }
  }, [fetchPage])
  useEffect(() => {
    let active = true
    Promise.all([api.get('/api/categories'), api.get('/api/departments')])
      .then(([categoryResponse, departmentResponse]) => {
        if (active) { setCategories(categoryResponse.data); setDepartments(departmentResponse.data) }
      })
      .catch(() => { if (active) setError('Filter options could not be loaded.') })
    return () => { active = false }
  }, [])
  useEffect(() => {
    if (!isAdmin) return
    let active = true
    const check = () => api.get('/api/ai/status')
      .then(({ data }) => { if (active) setAiAvailable(data.available) })
      .catch(() => { if (active) setAiAvailable(false) })
    if (aiAvailable) { void check(); return () => { active = false } }
    // While the notice is shown, look again, so that it goes away when the service starts.
    const timer = window.setInterval(check, 15000)
    return () => { active = false; window.clearInterval(timer) }
  }, [isAdmin, aiAvailable])
  const waiting = items.some(isBusy)
  useEffect(() => {
    if (!waiting) return
    const timer = window.setInterval(() => { void reload() }, 5000)
    return () => window.clearInterval(timer)
  }, [waiting, reload])

  const act = async (item: KnowledgeItem, operation: () => Promise<unknown>, message: string) => {
    setWorkingId(item.id)
    setError('')
    setSuccess('')
    try { await operation(); setSuccess(message); await reload() }
    catch (requestError) { setError(errorMessage(requestError, 'The change could not be saved.')) }
    finally { setWorkingId('') }
  }
  const changeStatus = (item: KnowledgeItem, to: string, comment?: string) => act(item,
    () => api.patch(`${endpoint}/${item.id}/status`, { status: approvalStatuses.indexOf(to), comment }),
    `"${item.title}" is now ${label(to).toLowerCase()}.`)
  const remove = (item: KnowledgeItem) => {
    if (window.confirm(`Delete "${item.title}"? The file and its extracted text will be removed permanently.`))
      void act(item, () => api.delete(`${endpoint}/${item.id}`), `"${item.title}" was deleted.`)
  }
  const download = async (item: KnowledgeItem) => {
    setError('')
    try {
      const { data } = await api.get<Blob>(`${endpoint}/${item.id}/file`, { responseType: 'blob' })
      const url = URL.createObjectURL(data)
      const anchor = document.createElement('a')
      anchor.href = url
      anchor.download = item.fileName
      anchor.click()
      URL.revokeObjectURL(url)
    } catch { setError('The file could not be downloaded.') }
  }
  const filter = (set: (value: string) => void) => (value: string) => { set(value); setPage(1) }
  const totalPages = Math.max(1, Math.ceil(total / pageSize))
  const columns = isAdmin ? 9 : 6

  return <section className="admin-page">
    <div className="admin-page-intro"><h2>Knowledge Base</h2><p>{isAdmin ? 'Upload, review and publish support documents' : 'Approved guides and procedures'}</p></div>
    {error && <p className="admin-error" role="alert">{error}</p>}
    {success && <p className="admin-success" role="status">{success}<button type="button" onClick={() => setSuccess('')} aria-label="Dismiss"><X size={14}/></button></p>}
    {isAdmin && !aiAvailable && <p className="kb-notice" role="status">The document processing service is not available. You can still upload documents; they will wait in the queue.</p>}
    <div className="admin-toolbar kb-toolbar">
      <input aria-label="Search documents" placeholder="Search by title or file name" value={search} onChange={event => filter(setSearch)(event.target.value)}/>
      <select aria-label="Category" value={categoryId} onChange={event => filter(setCategoryId)(event.target.value)}>
        <option value="">All categories</option>{categories.map(item => <option key={item.categoryId} value={item.categoryId}>{item.categoryName}</option>)}
      </select>
      <select aria-label="Department" value={departmentId} onChange={event => filter(setDepartmentId)(event.target.value)}>
        <option value="">All departments</option>{departments.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
      </select>
      {isAdmin && <select aria-label="Approval status" value={approvalStatus} onChange={event => filter(setApprovalStatus)(event.target.value)}>
        <option value="">All approval statuses</option>{approvalStatuses.map(value => <option key={value} value={value}>{label(value)}</option>)}
      </select>}
      {isAdmin && <button type="button" className="primary" onClick={() => setUploading(true)}><Plus size={15}/> Upload Document</button>}
    </div>
    <section className="admin-card">
      <header><div><h3>Documents</h3></div><span>{total} documents</span></header>
      <div className="admin-table-wrap"><table>
        <thead><tr><th>Title</th><th>Type</th><th>Category</th><th>Department</th>{isAdmin && <th>Uploaded by</th>}<th>Upload date</th>{isAdmin && <><th>Processing</th><th>Approval</th></>}<th>Actions</th></tr></thead>
        <tbody>
          {loading && <tr><td colSpan={columns}>Loading documents…</td></tr>}
          {!loading && items.length === 0 && <tr><td colSpan={columns}>No documents match.</td></tr>}
          {!loading && items.map(item => <tr key={item.id}>
            <td>{item.title}<small className="kb-subtle">{item.fileName}</small></td>
            <td>{item.fileType.toUpperCase()}</td>
            <td>{item.category}</td>
            <td>{item.department ?? '—'}</td>
            {isAdmin && <td>{item.uploadedBy}</td>}
            <td>{formatDate(item.uploadedAtUtc)}</td>
            {isAdmin && <>
              <td><StatusChip value={item.processingStatus!}/>{item.processingError && <small className="kb-error-text">{item.processingError}</small>}<IndexingNote item={item}/></td>
              <td><StatusChip value={item.approvalStatus!}/><small className="kb-subtle">{label(item.accessLevel)}</small></td>
            </>}
            <td className="kb-actions">
              <button type="button" className="admin-link-button" onClick={() => void download(item)}><Download size={11}/> Download</button>
              {isAdmin && <>
                <button type="button" className="admin-link-button" onClick={() => setDetailsId(item.id)}>Details</button>
                {nextActions[item.approvalStatus!].map(action => <button type="button" key={action.to} className="admin-link-button"
                  disabled={workingId === item.id || (action.to === 'Approved' && item.processingStatus !== 'Completed')}
                  onClick={() => action.to === 'Rejected' ? setRejecting(item) : void changeStatus(item, action.to)}>{action.text}</button>)}
                <button type="button" className="admin-link-button" disabled={workingId === item.id || isBusy(item)}
                  onClick={() => void act(item, () => api.post(`${endpoint}/${item.id}/reprocess`), `"${item.title}" was queued for processing.`)}>Reprocess</button>
                <button type="button" className="admin-link-button kb-danger" disabled={workingId === item.id} onClick={() => remove(item)}>Delete</button>
              </>}
            </td>
          </tr>)}
        </tbody>
      </table></div>
      <footer className="admin-pagination"><span>Page {page} of {totalPages}</span>
        <button type="button" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</button>
        <button type="button" disabled={page >= totalPages} onClick={() => setPage(page + 1)}>Next</button></footer>
    </section>
    {uploading && <UploadModal categories={categories} departments={departments} onClose={() => setUploading(false)}
      onUploaded={() => { setUploading(false); setSuccess('Document uploaded as a draft.'); void reload() }}/>}
    {rejecting && <RejectModal item={rejecting} onClose={() => setRejecting(null)}
      onReject={comment => { setRejecting(null); void changeStatus(rejecting, 'Rejected', comment) }}/>}
    {detailsId && <DetailsModal id={detailsId} onClose={() => setDetailsId('')}/>}
  </section>
}
