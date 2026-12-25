import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { ArrowLeft, CheckCircle2, CircleAlert, MessageSquare, Paperclip, RotateCcw, Send, Upload, X } from 'lucide-react'
import { api, getUserTimezone } from './api'
import './requester.css'

export type RequesterUser = { id: string; displayName: string; email: string; employeeId?: string | null; department?: string | null; roles?: string[] }
type Ticket = {
  id: string; ticketNumber: string; title: string; description?: string; category: string; status: number; priority: number
  createdAtUtc: string; updatedAtUtc: string; resolvedAtUtc: string | null; assignedToDisplayName: string | null
  assignedToUserId: string | null; teamName: string | null; resolutionRemainingMinutes: number | null; slaBreached: boolean
  resolutionSummary?: string | null
}
type TicketDetail = Ticket & { createdByUserId: string; comments: { id: string; authorUserId: string; body: string; isInternal: boolean; createdAtUtc: string }[]; sla: { resolutionDeadlineUtc: string } | null }
type Attachment = { id: string; fileName: string; contentType: string; fileSize: number; createdAtUtc: string }
const statuses: Record<number, string> = { 0: 'Open', 1: 'Assigned', 2: 'In Progress', 3: 'Pending', 4: 'Resolved', 5: 'Closed', 6: 'Reopened' }
const isResolvedStatus = (status: number) => status === 4 || status === 5
const priorities: Record<number, string> = { 1: 'P1 Critical', 2: 'P2 High', 3: 'P3 Medium', 4: 'P4 Low', 5: 'P5 Planning' }
const dateLabel = (value: string) => new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: getUserTimezone() }).format(new Date(value))
const timeLabel = (value: string) => new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit', timeZone: getUserTimezone() }).format(new Date(value))
const statusClass = (status: number) => `requester-status status-${status}`
const priorityClass = (priority: number) => `requester-priority priority-${priority}`
function useTickets() {
  const [items, setItems] = useState<Ticket[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const reload = async () => {
    try { const response = await api.get('/api/incidents', { params: { status: 'all', page: 1, pageSize: 100, sort: 'newest' } }); setItems(response.data.items); setError('') }
    catch { setError('Your incidents could not be loaded. Please try again.') }
    finally { setLoading(false) }
  }
  useEffect(() => { void reload() }, [])
  return { items, loading, error, reload }
}

export function RequesterDashboard({ user }: { user: RequesterUser }) {
  const navigate = useNavigate()
  const { items, loading, error, reload } = useTickets()
  const [updates, setUpdates] = useState<{ ticket: Ticket; author: string; body: string; createdAtUtc: string }[]>([])
  const total = items.length
  const open = items.filter(item => item.status === 0 || item.status === 1 || item.status === 6).length
  const inProgress = items.filter(item => item.status === 2 || item.status === 3).length
  const resolved = items.filter(item => isResolvedStatus(item.status)).length
  useEffect(() => {
    let live = true
    Promise.all(items.slice(0, 8).map(async ticket => {
      try { const response = await api.get(`/api/incidents/${ticket.id}`); return (response.data.comments as TicketDetail['comments']).filter(comment => !comment.isInternal).map(comment => ({ ticket, author: comment.authorUserId === user.id ? `${user.displayName} (You)` : 'Support team', body: comment.body, createdAtUtc: comment.createdAtUtc })) }
      catch { return [] }
    })).then(groups => { if (live) setUpdates(groups.flat().sort((a, b) => Date.parse(b.createdAtUtc) - Date.parse(a.createdAtUtc)).slice(0, 4)) })
    return () => { live = false }
  }, [items, user.id, user.displayName])
  const reopen = async (ticket: Ticket) => { try { await api.post(`/api/incidents/${ticket.id}/reopen`); await reload() } catch { window.alert('This incident could not be reopened.') } }
  return <section className="requester-page">
    {error && <div className="requester-error" role="alert"><CircleAlert size={16}/>{error}<button onClick={() => void reload()}>Retry</button></div>}
    <div className="requester-metrics">
      <Metric label="My total incidents" value={loading ? '—' : total} note="All reported tickets" tone="blue"/>
      <Metric label="Open incidents" value={loading ? '—' : open} note="Waiting for assignment" tone="orange"/>
      <Metric label="In progress" value={loading ? '—' : inProgress} note="Being investigated" tone="blue"/>
      <Metric label="Resolved" value={loading ? '—' : resolved} note="Review the resolution" tone="green"/>
    </div>
    <div className="requester-dashboard-grid">
      <section className="requester-card requester-recent"><div className="requester-card-heading"><div><h3>Recently Updated Incidents</h3><p>Your reported incidents and current resolution status</p></div><button className="requester-link" onClick={() => navigate('/incidents')}>View All My Incidents</button></div>
        <div className="requester-table-wrap"><table><thead><tr><th>Ticket</th><th>Issue</th><th>Status</th><th>Updated ({getUserTimezone()})</th><th>Action</th></tr></thead><tbody>
          {items.slice().sort((a,b) => Date.parse(b.updatedAtUtc)-Date.parse(a.updatedAtUtc)).slice(0,5).map(item => <tr key={item.id}><td><button className="requester-ticket-link" onClick={() => navigate(`/incidents/${item.id}`)}>{item.ticketNumber}</button></td><td>{item.title}</td><td><span className={statusClass(item.status)}>{statuses[item.status]}</span></td><td>{timeLabel(item.updatedAtUtc)}</td><td>{item.status === 4 ? <button className="requester-small-button" onClick={() => void reopen(item)}>Reopen</button> : <button className="requester-small-button" onClick={() => navigate(`/incidents/${item.id}`)}>{item.status === 3 ? 'Reply' : 'Comment'}</button>}</td></tr>)}
          {!loading && !items.length && <tr><td colSpan={5} className="requester-empty">No incidents yet. Create one to get started.</td></tr>}
        </tbody></table></div>
      </section>
      <section className="requester-card requester-updates"><div className="requester-card-heading"><div><h3>Public Support Updates</h3><p>Latest replies from assigned engineers</p></div></div>
        {updates.length ? updates.map((update, index) => <button className="requester-update" key={`${update.ticket.id}-${index}`} onClick={() => navigate(`/incidents/${update.ticket.id}`)}><span><strong>{update.ticket.ticketNumber}</strong><time>{timeLabel(update.createdAtUtc)}</time></span><b>{update.author}</b><p>{update.body}</p></button>) : <p className="requester-empty requester-update-empty">Public engineer replies will appear here.</p>}
      </section>
    </div>
  </section>
}
function Metric({ label, value, note, tone }: { label: string; value: number | string; note: string; tone: string }) { return <article className="requester-metric"><div className="requester-metric-label">{label}<span className={tone}>●</span></div><strong>{value}</strong><small>{note}</small></article> }

export function RequesterCreateIncident({ user }: { user: RequesterUser }) {
  const navigate = useNavigate()
  const [categories, setCategories] = useState<{ categoryId: string; categoryName: string; description?: string }[]>([])
  const [policies, setPolicies] = useState<{ priority: number; responseMinutes: number; resolutionMinutes: number; isActive: boolean }[]>([])
  const [form, setForm] = useState({ title: '', description: '', category: '', affectedSystem: '', priority: 2 })
  const [files, setFiles] = useState<File[]>([])
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  useEffect(() => {
    let live = true
    Promise.all([api.get('/api/categories'), api.get('/api/sla/policies')]).then(([categoryResponse, policyResponse]) => {
      if (!live) return
      const activeCategories = categoryResponse.data.filter((item: { isActive?: boolean }) => item.isActive !== false)
      setCategories(activeCategories)
      setPolicies(policyResponse.data)
      if (activeCategories.length) setForm(current => ({ ...current, category: current.category || activeCategories[0].categoryName }))
    }).catch(() => { if (live) setError('Incident categories and SLA targets could not be loaded.') })
    return () => { live = false }
  }, [])
  const selectedPolicy = policies.find(policy => policy.priority === form.priority && policy.isActive)
  const formatTarget = (minutes: number) => minutes >= 60 && minutes % 60 === 0 ? `${minutes / 60} hours` : `${minutes} minutes`
  const addFiles = (selection: FileList | null) => {
    if (!selection) return
    const accepted = Array.from(selection)
    const allowed = /\.(png|jpe?g|pdf|txt|log)$/i
    if (accepted.some(file => !allowed.test(file.name) || file.size > 10 * 1024 * 1024)) {
      setError('Choose PNG, JPG, PDF, or TXT/LOG files up to 10 MB each.')
      return
    }
    if ([...files, ...accepted].reduce((sum, file) => sum + file.size, 0) > 20 * 1024 * 1024) {
      setError('Combined attachments must be 20 MB or less.')
      return
    }
    setError('')
    setFiles(current => [...current, ...accepted].slice(0, 5))
  }
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setSaving(true)
    setError('')
    try {
      const description = `${form.affectedSystem.trim() ? `Affected application/device: ${form.affectedSystem.trim()}\n\n` : ''}${form.description.trim()}`
      const { data } = await api.post('/api/incidents', { title: form.title.trim(), category: form.category, description, priority: form.priority, teamId: null })
      if (files.length) {
        const body = new FormData()
        files.forEach(file => body.append('files', file))
        await api.post(`/api/incidents/${data.id}/attachments`, body)
      }
      navigate(`/incidents/${data.id}`, { state: { createdTicketNumber: data.ticketNumber } })
    } catch (requestError) {
      const message = (requestError as { response?: { data?: { message?: string } } }).response?.data?.message
      setError(message || 'Incident submission failed. If it was already created, open My Incidents and add the attachments there.')
    } finally { setSaving(false) }
  }
  const clear = () => { setForm({ title: '', description: '', category: categories[0]?.categoryName || '', affectedSystem: '', priority: 2 }); setFiles([]); setError('') }
  const urgency = [
    { value: 4, label: 'P4 Low', note: 'Minor inconvenience' },
    { value: 3, label: 'P3 Medium', note: 'Workaround available' },
    { value: 2, label: 'P2 High', note: 'Blocking my daily work' },
    { value: 1, label: 'P1 Critical', note: 'Department outage' }
  ]
  return <section className="requester-page requester-create-page">{error && <div className="requester-error" role="alert"><CircleAlert size={15}/>{error}</div>}
    <div className="requester-create-grid"><form className="requester-card requester-create-form" onSubmit={submit}><header><h3>Incident Details</h3><p>Provide clear symptoms and affected systems so IT can route your request to the right team.</p></header><label>Incident Summary <em>*</em><input required minLength={3} maxLength={200} value={form.title} onChange={event => setForm({ ...form, title: event.target.value })} placeholder="e.g., Unable to connect to Finance ERP reporting database"/></label><div className="requester-create-fields"><label>Issue Category <em>*</em><select required value={form.category} onChange={event => setForm({ ...form, category: event.target.value })}>{categories.map(category => <option key={category.categoryId} value={category.categoryName}>{category.categoryName}</option>)}</select></label><label>Affected Application or Device<input value={form.affectedSystem} onChange={event => setForm({ ...form, affectedSystem: event.target.value })} placeholder="Finance ERP (SAP / SQL Replica)"/></label></div><fieldset className="requester-urgency"><legend>Business Urgency <em>*</em></legend>{urgency.map(option => <label key={option.value} className={form.priority === option.value ? 'selected' : ''}><input type="radio" name="priority" value={option.value} checked={form.priority === option.value} onChange={() => setForm({ ...form, priority: option.value })}/><span><strong>{option.label}</strong><small>{option.note}</small></span></label>)}</fieldset><label>Detailed Description &amp; Error Message <em>*</em><textarea required minLength={3} maxLength={8000} value={form.description} onChange={event => setForm({ ...form, description: event.target.value })} placeholder="Describe what happened, when it started, and any error codes displayed…"/></label><div className="requester-file-field"><strong>Screenshots or Log Files</strong><label className="requester-file-drop"><Paperclip size={16}/><span><b>Attach diagnostic files</b><small>PNG, JPG, PDF, or TXT/LOG up to 10 MB each · 5 files max</small></span><span className="requester-file-button">Add Screenshot<input type="file" multiple accept=".png,.jpg,.jpeg,.pdf,.txt,.log" onChange={event => { addFiles(event.target.files); event.target.value = '' }}/></span></label>{files.map((file, index) => <div className="requester-file-chip" key={`${file.name}-${file.lastModified}`}><span>{file.name} · {(file.size / 1024).toFixed(0)} KB</span><button type="button" aria-label={`Remove ${file.name}`} onClick={() => setFiles(current => current.filter((_, fileIndex) => fileIndex !== index))}><X size={13}/></button></div>)}</div><footer><button type="button" className="requester-small-button" onClick={clear}>Clear Form</button><button className="requester-primary" disabled={saving || !categories.length}><Upload size={14}/>{saving ? 'Submitting…' : 'Submit Incident'}</button></footer></form><aside className="requester-create-side"><section className="requester-card requester-sla-preview"><header><h3>Expected SLA &amp; Routing</h3><span className={priorityClass(form.priority)}>{priorities[form.priority]}</span></header><p>Based on your selected category and urgency, ResolveIT will automatically route this ticket with the targets below.</p><dl><dt>Assigned Queue</dt><dd>Automatic routing</dd><dt>First Response Target</dt><dd>{selectedPolicy ? formatTarget(selectedPolicy.responseMinutes) : 'Loading…'}</dd><dt>Resolution Target</dt><dd>{selectedPolicy ? formatTarget(selectedPolicy.resolutionMinutes) : 'Loading…'}</dd><dt>Requester</dt><dd>{user.displayName}{user.department ? ` (${user.department})` : ''}</dd></dl></section><section className="requester-card requester-before-submit"><h3><CircleAlert size={14}/>Before You Submit</h3><p>For company-wide outages affecting multiple departments, select P1 Critical so the support team can prioritize the incident immediately.</p></section></aside></div>
  </section>
}

export function RequesterIncidents() {
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const { items, loading, error, reload } = useTickets()
  const [filter, setFilter] = useState('all')
  const [priority, setPriority] = useState('all')
  const search = (searchParams.get('search') || '').trim().toLowerCase()
  const filtered = useMemo(() => items.filter(item => {
    const matchesStatus = filter === 'all' || (filter === 'open' ? item.status === 0 || item.status === 1 || item.status === 6 : filter === 'resolved' ? isResolvedStatus(item.status) : String(item.status) === filter)
    const matchesPriority = priority === 'all' || item.priority === Number(priority)
    const matchesSearch = !search || `${item.ticketNumber} ${item.title} ${item.category} ${item.assignedToDisplayName || ''}`.toLowerCase().includes(search)
    return matchesStatus && matchesPriority && matchesSearch
  }), [items, filter, priority, search])
  const reopen = async (ticket: Ticket) => { try { await api.post(`/api/incidents/${ticket.id}/reopen`); await reload() } catch { window.alert('This incident could not be reopened.') } }
  const tabs = [['all','All'],['2','In Progress'],['3','Pending'],['open','Open'],['resolved','Resolved']]
  return <section className="requester-page requester-list-page"><div className="requester-list-toolbar"><div className="requester-tabs">{tabs.map(([value,label]) => <button key={value} className={filter === value ? 'selected' : ''} onClick={() => setFilter(value)}>{label} ({value === 'all' ? items.length : value === 'resolved' ? items.filter(item => isResolvedStatus(item.status)).length : value === 'open' ? items.filter(item => item.status === 0 || item.status === 1 || item.status === 6).length : items.filter(item => String(item.status) === value).length})</button>)}</div><select aria-label="Filter by priority" value={priority} onChange={event => setPriority(event.target.value)}><option value="all">All Priorities</option>{[1,2,3,4,5].map(value => <option key={value} value={value}>{priorities[value]}</option>)}</select></div>
    {error && <div className="requester-error" role="alert">{error}<button onClick={() => void reload()}>Retry</button></div>}
    <div className="requester-card requester-list-card"><div className="requester-table-wrap"><table><thead><tr><th>Ticket</th><th>Incident Summary</th><th>Priority</th><th>Status</th><th>Assigned Engineer</th><th>Updated ({getUserTimezone()})</th><th>Action</th></tr></thead><tbody>{loading ? <tr><td colSpan={7} className="requester-empty">Loading your incidents…</td></tr> : filtered.map(item => <tr key={item.id}><td><button className="requester-ticket-link" onClick={() => navigate(`/incidents/${item.id}`)}>{item.ticketNumber}</button></td><td>{item.title}</td><td><span className={priorityClass(item.priority)}>{priorities[item.priority]}</span></td><td><span className={statusClass(item.status)}>{statuses[item.status]}</span></td><td>{item.assignedToDisplayName || item.teamName || 'Not assigned'}</td><td>{dateLabel(item.updatedAtUtc)}</td><td>{item.status === 4 ? <button className="requester-small-button" onClick={() => void reopen(item)}>Reopen</button> : <button className="requester-small-button" onClick={() => navigate(`/incidents/${item.id}`)}>{isResolvedStatus(item.status) ? 'View Summary' : item.status === 3 ? 'Reply' : 'View Thread'}</button>}</td></tr>)}{!loading && !filtered.length && <tr><td colSpan={7} className="requester-empty">No incidents match this filter.</td></tr>}</tbody></table></div></div>
  </section>
}

export function RequesterIncidentDetail({ user }: { user: RequesterUser }) {
  const { id = '' } = useParams(); const navigate = useNavigate()
  const [item, setItem] = useState<TicketDetail | null>(null); const [comment, setComment] = useState(''); const [error, setError] = useState(''); const [success, setSuccess] = useState(''); const [saving, setSaving] = useState(false)
  const [attachments, setAttachments] = useState<Attachment[]>([])
  const load = async () => { try { const [response, attachmentResponse] = await Promise.all([api.get(`/api/incidents/${id}`), api.get(`/api/incidents/${id}/attachments`)]); setItem(response.data); setAttachments(attachmentResponse.data); setError('') } catch { setError('Incident details could not be loaded.') } }
  useEffect(() => { void load() }, [id])
  const postComment = async (event: FormEvent) => { event.preventDefault(); if (!comment.trim()) return; setSaving(true); try { await api.post(`/api/incidents/${id}/comments`, { body: comment.trim(), isInternal: false }); setComment(''); setSuccess('Your public reply was posted.'); await load() } catch { setError('Your reply could not be posted.') } finally { setSaving(false) } }
  const changeResolution = async (action: 'confirm-resolution' | 'reopen') => { setSaving(true); setError(''); try { await api.post(`/api/incidents/${id}/${action}`); await load(); setSuccess(action === 'reopen' ? 'Incident reopened.' : 'Resolution confirmed.') } catch { setError(action === 'reopen' ? 'Incident could not be reopened.' : 'Resolution could not be confirmed.') } finally { setSaving(false) } }
  const uploadAttachments = async (files: FileList | null) => {
    if (!files?.length) return
    const body = new FormData()
    Array.from(files).forEach(file => body.append('files', file))
    setSaving(true)
    try { await api.post(`/api/incidents/${id}/attachments`, body); setSuccess('Attachment uploaded.'); await load() }
    catch (uploadError) { setError((uploadError as { response?: { data?: { message?: string } } }).response?.data?.message || 'Attachment could not be uploaded.') }
    finally { setSaving(false) }
  }
  const downloadAttachment = async (attachment: Attachment) => {
    try {
      const response = await api.get(`/api/incidents/${id}/attachments/${attachment.id}`, { responseType: 'blob' })
      const url = URL.createObjectURL(response.data)
      const anchor = document.createElement('a'); anchor.href = url; anchor.download = attachment.fileName; anchor.click()
      URL.revokeObjectURL(url)
    } catch { setError('Attachment could not be downloaded.') }
  }
  if (!item) return <section className="requester-page">{error || 'Loading incident…'}</section>
  const publicComments = item.comments.filter(entry => !entry.isInternal).sort((a,b) => Date.parse(a.createdAtUtc)-Date.parse(b.createdAtUtc))
  return <section className="requester-page requester-detail-page"><div className="requester-detail-title"><button className="requester-back" onClick={() => navigate('/incidents')} aria-label="Back to incidents"><ArrowLeft size={16}/></button><div><div className="requester-detail-meta"><span>{item.ticketNumber}</span><span className={priorityClass(item.priority)}>{priorities[item.priority]}</span><span className={statusClass(item.status)}>{statuses[item.status]}</span></div><h2>{item.title}</h2></div>{item.status === 4 && <button className="requester-outline-action" disabled={saving} onClick={() => void changeResolution('confirm-resolution')}><CheckCircle2 size={15}/>Confirm Issue Resolved</button>}</div>
    {error && <div className="requester-error" role="alert">{error}</div>}{success && <p className="requester-success" role="status">{success}</p>}
    <div className="requester-timeline"><span><CheckCircle2/>Reported <small>{timeLabel(item.createdAtUtc)} UTC</small></span><span><CheckCircle2/>Assigned <small>{item.assignedToDisplayName || item.teamName || 'Waiting'} </small></span><span className={item.status === 2 ? 'active' : ''}><MessageSquare/>In Progress <small>{statuses[item.status]}</small></span><span><CheckCircle2/>Resolution <small>{item.resolvedAtUtc ? dateLabel(item.resolvedAtUtc) : item.sla?.resolutionDeadlineUtc ? `Target ${timeLabel(item.sla.resolutionDeadlineUtc)} UTC` : 'Target pending'}</small></span></div>
    {item.status === 5 && item.resolutionSummary && <section className="requester-card requester-description"><h3>Resolution Summary</h3><p>{item.resolutionSummary}</p></section>}
    <div className="requester-detail-grid"><div className="requester-detail-main"><section className="requester-card requester-description"><h3>Reported Issue Description</h3><p>{item.description || 'No description provided.'}</p></section>{item.status === 4 && item.resolutionSummary && <section className="requester-card requester-description"><h3>Resolution Summary</h3><p>{item.resolutionSummary}</p></section>}<section className="requester-card requester-conversation"><h3>Public Support Conversation</h3><p className="requester-subtitle">All replies here are shared between you and your assigned support engineer.</p><div className="requester-comments">{publicComments.length ? publicComments.map(entry => <article key={entry.id} className={entry.authorUserId === user.id ? 'mine' : ''}><header><strong>{entry.authorUserId === user.id ? `${user.displayName} (You)` : 'Support Engineer'}</strong><time>{dateLabel(entry.createdAtUtc)}</time></header><p>{entry.body}</p></article>) : <p className="requester-empty">No public replies yet.</p>}</div><form onSubmit={postComment}><label htmlFor="requester-reply">Add a Public Reply</label><textarea id="requester-reply" value={comment} onChange={event => setComment(event.target.value)} placeholder="Share an update or answer the engineer’s question…" required/><button className="requester-primary" disabled={saving || !comment.trim()}><Send size={14}/>Post Comment</button></form></section></div><aside className="requester-detail-side"><section className="requester-card"><h3>Ticket Summary</h3><dl><dt>Category</dt><dd>{item.category}</dd><dt>Assigned Team</dt><dd>{item.teamName || 'Pending assignment'}</dd><dt>Assigned Engineer</dt><dd>{item.assignedToDisplayName || 'Not assigned'}</dd><dt>SLA Remaining</dt><dd className={item.slaBreached ? 'breached' : ''}>{item.resolutionRemainingMinutes == null ? 'Not available' : item.resolutionRemainingMinutes <= 0 ? 'Overdue' : `${Math.floor(item.resolutionRemainingMinutes/60)}h ${item.resolutionRemainingMinutes%60}m remaining`}</dd></dl></section><section className="requester-card requester-attachments"><header><h3>Attachments</h3><label className="requester-upload-control"><Paperclip size={13}/>Add File<input type="file" multiple accept=".png,.jpg,.jpeg,.pdf,.txt,.log" disabled={saving} onChange={event => { void uploadAttachments(event.target.files); event.target.value = '' }}/></label></header>{attachments.length ? attachments.map(attachment => <button className="requester-attachment" key={attachment.id} onClick={() => void downloadAttachment(attachment)}><Paperclip size={13}/><span>{attachment.fileName}</span><small>{(attachment.fileSize/1024).toFixed(0)} KB</small></button>) : <p className="requester-empty">No attachments were added to this incident.</p>}{item.status === 4 && <button className="requester-reopen" disabled={saving} onClick={() => void changeResolution('reopen')}><RotateCcw size={14}/>Reopen Incident</button>}</section></aside></div>
  </section>
}

export function RequesterProfile({ user, onUserUpdate }: { user: RequesterUser; onUserUpdate: (user: RequesterUser) => void }) {
  const [profile, setProfile] = useState({ displayName: user.displayName, employeeId: user.employeeId || '', department: user.department || '' })
  const [password, setPassword] = useState({ currentPassword: '', newPassword: '', confirmPassword: '' })
  const [preferences, setPreferences] = useState(() => JSON.parse(localStorage.getItem(`resolveit-preferences-${user.id}`) || '{"replies":true,"status":true,"resolution":true}') as Record<string, boolean>)
  const [message, setMessage] = useState(''); const [error, setError] = useState(''); const [saving, setSaving] = useState(false)
  const saveProfile = async (event: FormEvent) => { event.preventDefault(); setSaving(true); setError(''); try { const { data } = await api.put('/api/auth/profile', profile); onUserUpdate(data); setMessage('Profile details saved.') } catch { setError('Profile details could not be saved.') } finally { setSaving(false) } }
  const savePreferences = (event: FormEvent) => { event.preventDefault(); localStorage.setItem(`resolveit-preferences-${user.id}`, JSON.stringify(preferences)); setMessage('Notification preferences saved on this device.') }
  const updatePassword = async (event: FormEvent) => { event.preventDefault(); if (password.newPassword !== password.confirmPassword) { setError('The new passwords do not match.'); return } setSaving(true); setError(''); try { const { data } = await api.post('/api/auth/change-password', { currentPassword: password.currentPassword, newPassword: password.newPassword }); setMessage(data.message); setPassword({ currentPassword: '', newPassword: '', confirmPassword: '' }) } catch (requestError) { setError((requestError as { response?: { data?: { message?: string } } }).response?.data?.message || 'Password could not be updated.') } finally { setSaving(false) } }
  const initials = user.displayName.split(/\s+/).map(value => value[0]).slice(0,2).join('').toUpperCase()
  return <section className="requester-page requester-profile-page">{error && <div className="requester-error">{error}</div>}{message && <div className="requester-success">{message}</div>}<div className="requester-profile-grid"><section className="requester-card requester-identity"><div className="requester-profile-avatar">{initials}</div><h3>{user.displayName}</h3><p>Employee Support</p><span>Requester Role</span><dl><dt>Email</dt><dd>{user.email}</dd><dt>Department</dt><dd>{user.department || 'Not set'}</dd><dt>Employee ID</dt><dd>{user.employeeId || 'Not set'}</dd></dl></section><div className="requester-profile-sections"><form className="requester-card requester-form" onSubmit={saveProfile}><h3>Employee Details</h3><label>Display name<input value={profile.displayName} onChange={event => setProfile({ ...profile, displayName: event.target.value })} required/></label><label>Department<input value={profile.department} onChange={event => setProfile({ ...profile, department: event.target.value })}/></label><label>Employee ID<input value={profile.employeeId} onChange={event => setProfile({ ...profile, employeeId: event.target.value })}/></label><button className="requester-primary" disabled={saving}>Save Profile</button></form><form className="requester-card requester-form" onSubmit={savePreferences}><h3>Notification Preferences</h3><p className="requester-subtitle">Choose how you receive updates on your reported incidents</p>{[['replies','Public Engineer Replies','Receive email and real-time portal alerts when an engineer comments'],['status','Status & Assignment Changes','Notify when your incident moves from Open to In Progress or Pending'],['resolution','Resolution Summary','Send resolution notes and reopen window details when closed']].map(([key,title,description]) => <label className="requester-toggle" key={key}><span><strong>{title}</strong><small>{description}</small></span><input type="checkbox" checked={preferences[key]} onChange={event => setPreferences({ ...preferences, [key]: event.target.checked })}/></label>)}<button className="requester-primary">Save Preferences</button></form><form className="requester-card requester-form" onSubmit={updatePassword}><h3>Account Security</h3><p className="requester-subtitle">Update your ResolveIT password</p><div className="requester-password-fields"><label>Current Password<input type="password" autoComplete="current-password" value={password.currentPassword} onChange={event => setPassword({ ...password, currentPassword: event.target.value })} required/></label><label>New Password<input type="password" minLength={12} autoComplete="new-password" placeholder="Min. 12 characters" value={password.newPassword} onChange={event => setPassword({ ...password, newPassword: event.target.value })} required/></label><label>Confirm Password<input type="password" minLength={12} autoComplete="new-password" placeholder="Repeat new password" value={password.confirmPassword} onChange={event => setPassword({ ...password, confirmPassword: event.target.value })} required/></label></div><button className="requester-outline-action" disabled={saving}>Update Password</button></form></div></div></section>
}
