import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { Activity, CheckCircle2, CircleAlert, Download, Plus, ShieldCheck, Ticket, Users, X } from 'lucide-react'
import { api } from './api'
import './admin.css'

type User = { id: string; displayName: string; email: string; roles?: string[]; isActive?: boolean }
type Team = { id: string; name: string; isActive: boolean }
type Category = { categoryId: string; categoryName: string; description: string | null; isActive: boolean }
type AuditRow = { id: string; actorUserId: string | null; actorDisplayName: string | null; action: string; entityType: string; entityId: string; details: string | null; outcome: string | null; correlationId: string | null; createdAtUtc: string }
type AdminSummary = {
  totalUsers: number; activeUsers: number; totalIncidents: number; openIncidents: number; unassignedIncidents: number
  resolvedIncidents: number; closedIncidents: number; slaBreaches: number; slaCompliance: number | null
  priorityBreakdown: { priorityValue: number; count: number }[]
  teamPerformance: { teamId: string; teamName: string; incidents: number; open: number; highPriority: number; members: number }[]
}

const roles = ['Admin', 'IncidentManager', 'SupportEngineer', 'Requester']
const roleLabels: Record<string, string> = { Admin: 'Admin', IncidentManager: 'Manager', SupportEngineer: 'Support Engineer', Requester: 'Employee' }
const priorities: Record<number, string> = { 1: 'P1 Critical', 2: 'P2 High', 3: 'P3 Medium', 4: 'P4 Low', 5: 'P5 Planning' }
const dateText = (value: string) => new Date(value).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' }) + ' UTC'

export function AdminDashboard() {
  const [summary, setSummary] = useState<AdminSummary | null>(null)
  const [policies, setPolicies] = useState<{ priority: number; responseMinutes: number; resolutionMinutes: number }[]>([])
  const [activity, setActivity] = useState<AuditRow[]>([])
  const [error, setError] = useState('')
  useEffect(() => {
    let active = true
    Promise.all([api.get('/api/dashboard/admin-summary'), api.get('/api/sla/policies'), api.get('/api/audit-logs', { params: { page: 1, pageSize: 8 } })])
      .then(([summaryResponse, policyResponse, activityResponse]) => { if (active) { setSummary(summaryResponse.data); setPolicies(policyResponse.data); setActivity(activityResponse.data.items) } })
      .catch(() => { if (active) setError('Some administration data could not be loaded.') })
    return () => { active = false }
  }, [])
  const activeIncidents = summary?.openIncidents ?? 0
  const priorityCount = (priority: number) => summary?.priorityBreakdown.find(item => item.priorityValue === priority)?.count ?? 0
  const policyByPriority = (priority: number) => policies.find(item => item.priority === priority)
  const stats = [
    ['Total users', summary?.totalUsers ?? 0, 'Directory accounts', Users, 'blue'], ['Active users', summary?.activeUsers ?? 0, summary?.totalUsers ? `${Math.round((summary.activeUsers / summary.totalUsers) * 100)}% enabled` : 'No accounts', ShieldCheck, 'green'],
    ['Total incidents', summary?.totalIncidents ?? 0, 'All recorded tickets', Ticket, 'blue'], ['Open incidents', activeIncidents, `${summary?.unassignedIncidents ?? 0} unassigned`, CircleAlert, 'orange'],
    ['Resolved incidents', summary?.resolvedIncidents ?? 0, 'Awaiting employee confirmation', CheckCircle2, 'green'], ['Closed incidents', summary?.closedIncidents ?? 0, 'Confirmed resolved', CheckCircle2, 'green'],
    ['SLA compliance', summary?.slaCompliance == null ? '—' : `${summary.slaCompliance}%`, 'Across tracked SLAs', Activity, 'green'], ['SLA breaches', summary?.slaBreaches ?? 0, 'Recorded breaches', CircleAlert, 'red'],
  ] as const
  return <section className="admin-page">{error && <p className="admin-error" role="alert">{error}</p>}
    <div className="admin-stat-grid">{stats.map(([label, value, note, Icon, tone]) => <article className="admin-stat" key={label}><div><span>{label}</span><Icon size={16}/></div><strong className={`tone-${tone}`}>{typeof value === 'number' ? value.toLocaleString() : value}</strong><small>{note}</small></article>)}</div>
    <div className="admin-columns"><section className="admin-card"><header><div><h3>Team Performance</h3><p>Current active ticket counts by support group</p></div><Link to="/teams">Manage Teams</Link></header><div className="admin-table-wrap"><table><thead><tr><th>Team</th><th>Members</th><th>Open</th><th>P1 / P2</th></tr></thead><tbody>{summary?.teamPerformance.map(team => <tr key={team.teamId}><td>{team.teamName}</td><td>{team.members}</td><td>{team.open}</td><td>{team.highPriority}</td></tr>)}{summary?.teamPerformance.length === 0 && <tr><td colSpan={4}>No support teams configured.</td></tr>}</tbody></table></div></section>
      <section className="admin-card"><header><div><h3>Incident Priority Distribution</h3><p>Active incidents across priority policies</p></div><Link to="/sla/policies">SLA Policies</Link></header><div className="admin-priority-list">{[1,2,3,4,5].map(priority => { const count = priorityCount(priority); const width = activeIncidents ? count / activeIncidents * 100 : 0; const policy = policyByPriority(priority); return <div key={priority}><div><strong>{priorities[priority]}</strong><span>{count} ({activeIncidents ? Math.round(width) : 0}%) · {policy ? `${policy.responseMinutes}m / ${policy.resolutionMinutes}m` : 'No policy'}</span></div><i><b className={`priority-${priority}`} style={{ width: `${width}%` }}/></i></div> })}</div></section></div>
    <section className="admin-card admin-activity"><header><div><h3>Recent System Activity</h3><p>Latest recorded actions across the application</p></div><Link to="/admin/audit">View Audit History</Link></header><ActivityRows rows={activity}/></section>
  </section>
}

function ActivityRows({ rows }: { rows: AuditRow[] }) {
  return <div className="admin-table-wrap"><table><thead><tr><th>Timestamp (UTC)</th><th>Actor</th><th>Event</th><th>Target</th><th>Result</th></tr></thead><tbody>{rows.map(row => <tr key={row.id}><td>{dateText(row.createdAtUtc)}</td><td>{row.actorDisplayName || row.actorUserId?.slice(0, 8) || 'System'}</td><td>{row.action}{row.details ? `: ${row.details}` : ''}</td><td>{row.entityType === 'Incident' ? <Link to={`/incidents/${row.entityId}`}>{row.entityId}</Link> : `${row.entityType} ${row.entityId}`}</td><td><span className="admin-chip">Recorded</span></td></tr>)}{rows.length === 0 && <tr><td colSpan={5}>No system activity is available yet.</td></tr>}</tbody></table></div>
}

export function AdminRoleManagement() {
  const [users, setUsers] = useState<User[]>([])
  useEffect(() => { let active = true; api.get('/api/users').then(async response => { const list = await Promise.all((response.data as User[]).map(async user => { try { const details = await api.get(`/api/users/${user.id}`); return { ...user, roles: details.data.roles } } catch { return user } })); if (active) setUsers(list) }).catch(() => undefined); return () => { active = false } }, [])
  const permissions = [ ['Create incidents and add public comments', true, true, true, true], ['View all organization incidents', true, true, true, false], ['Assign engineers, change priority and escalate', true, true, false, false], ['Add internal work notes and resolve tickets', true, true, true, false], ['Configure SLA policies and job categories', true, false, false, false], ['Provision users, roles and view audit history', true, false, false, false] ] as const
  return <section className="admin-page"><div className="admin-page-intro"><h2>Role Management</h2><p>Review role membership and the effective API access rules</p></div><div className="admin-role-cards">{roles.map(role => <article className="admin-card" key={role}><small>{roleLabels[role]}</small><strong>{users.filter(user => user.roles?.includes(role)).length}</strong><Link to="/users">Manage members</Link></article>)}</div><section className="admin-card"><header><div><h3>Role-Based Permission Matrix</h3><p>Permissions currently enforced by the application API</p></div><Link to="/users">Change user roles</Link></header><div className="admin-table-wrap"><table><thead><tr><th>Capability</th>{roles.map(role => <th key={role}>{roleLabels[role]}</th>)}</tr></thead><tbody>{permissions.map(row => <tr key={row[0]}><td>{row[0]}</td>{row.slice(1).map((enabled, index) => <td className={enabled ? 'admin-allow' : 'admin-deny'} key={roles[index]}>{enabled ? 'Allowed' : '—'}</td>)}</tr>)}</tbody></table></div></section></section>
}

export function AdminCreateUser() {
  const [teams, setTeams] = useState<Team[]>([])
  const [form, setForm] = useState({ displayName: '', email: '', employeeId: '', department: '', role: 'Requester', teamId: '' })
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [result, setResult] = useState<{ displayName: string; setupUrl?: string; invitationSent: boolean } | null>(null)
  useEffect(() => { api.get('/api/teams').then(response => setTeams(response.data)).catch(() => setError('Support teams could not be loaded.')) }, [])
  const submit = async (event: FormEvent) => { event.preventDefault(); if (form.role === 'SupportEngineer' && !form.teamId) { setError('A support engineer must be assigned to a support team.'); return } setSaving(true); setError(''); setResult(null); try { const response = await api.post('/api/users', { displayName: form.displayName.trim(), email: form.email.trim(), employeeId: form.employeeId.trim() || null, department: form.department.trim() || null, role: form.role, teamId: form.role === 'SupportEngineer' ? form.teamId : null }); setResult(response.data); setForm({ displayName: '', email: '', employeeId: '', department: '', role: 'Requester', teamId: '' }) } catch (requestError) { const message = (requestError as { response?: { data?: { message?: string } } }).response?.data?.message; setError(message || 'Could not provision this account.') } finally { setSaving(false) } }
  const update = (key: keyof typeof form, value: string) => setForm(current => ({ ...current, [key]: value }))
  return <section className="admin-page"><div className="admin-page-intro"><h2>Create User</h2><p>Provision an employee or IT support account with role based access</p></div>{error && <p className="admin-error" role="alert">{error}</p>}{result && <div className="admin-success" role="status"><span>{result.displayName} was created. {result.invitationSent ? 'An account setup invitation was sent.' : 'The account setup link is ready to share.'}{result.setupUrl && <> <a href={result.setupUrl}>Open setup link</a></>}</span><button onClick={() => setResult(null)} aria-label="Dismiss"><X size={14}/></button></div>}<section className="admin-card admin-create-card"><header><div><h3>Account Details &amp; Assignment</h3><p>New accounts receive an email link to set their password</p></div></header><form className="admin-user-form" onSubmit={submit}><label>Full name<input required maxLength={120} value={form.displayName} onChange={event => update('displayName',event.target.value)}/></label><label>Corporate email<input required type="email" value={form.email} onChange={event => update('email',event.target.value)}/></label><label>Department<input maxLength={120} value={form.department} onChange={event => update('department',event.target.value)}/></label><label>Employee ID<input maxLength={64} value={form.employeeId} onChange={event => update('employeeId',event.target.value)}/></label><label>System role<select value={form.role} onChange={event => update('role',event.target.value)}>{roles.map(role => <option value={role} key={role}>{roleLabels[role]}</option>)}</select></label>{form.role === 'SupportEngineer' && <label>Assigned team<select value={form.teamId} onChange={event => update('teamId',event.target.value)}><option value="">No team</option>{teams.filter(team => team.isActive).map(team => <option value={team.id} key={team.id}>{team.name}</option>)}</select></label>}<div className="admin-user-scope"><strong>{roleLabels[form.role]}</strong><p>{form.role === 'Admin' ? 'Full administration access, including user provisioning, role governance, SLA policies, and audit history.' : form.role === 'IncidentManager' ? 'Organization wide incident triage, assignment, escalation, and team monitoring.' : form.role === 'SupportEngineer' ? 'Assigned and team incident work, internal notes, and resolution actions.' : 'Self service incident reporting and personal ticket tracking.'}</p></div><footer><Link to="/users">User Management</Link><button className="primary" type="submit" disabled={saving}><Users size={14}/>{saving ? 'Provisioning…' : 'Provision User Account'}</button></footer></form></section></section>
}

export function AdminJobCategories() {
  const [categories, setCategories] = useState<Category[]>([])
  const [loading, setLoading] = useState(true)
  const [query, setQuery] = useState('')
  const [modal, setModal] = useState<Category | null | false>(false)
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [active, setActive] = useState(true)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const load = useCallback(async () => { try { const response = await api.get('/api/categories'); setCategories(response.data); setError('') } catch { setError('Incident categories could not be loaded.') } finally { setLoading(false) } }, [])
  useEffect(() => { void load() }, [load])
  const open = (category?: Category) => { setModal(category ?? null); setName(category?.categoryName ?? ''); setDescription(category?.description ?? ''); setActive(category?.isActive ?? true); setError('') }
  const save = async (event: FormEvent) => { event.preventDefault(); setError(''); try { const body = { categoryName: name.trim(), description: description.trim() || null, isActive: active }; if (modal) await api.put(`/api/categories/${modal.categoryId}`, body); else await api.post('/api/categories', body); setModal(false); setSuccess('Incident category saved.'); await load() } catch { setError('Could not save this category. Check that the name is unique and try again.') } }
  const toggle = async (category: Category) => { try { await api.put(`/api/categories/${category.categoryId}`, { categoryName: category.categoryName, description: category.description, isActive: !category.isActive }); setSuccess(`Category ${category.isActive ? 'deactivated' : 'activated'}.`); await load() } catch { setError('Category status could not be changed.') } }
  const filtered = useMemo(() => categories.filter(item => `${item.categoryName} ${item.description ?? ''}`.toLowerCase().includes(query.toLowerCase())), [categories, query])
  return <section className="admin-page"><div className="admin-page-intro"><h2>Incident Categories</h2><p>Configure incident classification categories used for support routing</p></div>{error && <p className="admin-error" role="alert">{error}</p>}{success && <p className="admin-success" role="status">{success}<button onClick={() => setSuccess('')} aria-label="Dismiss"><X size={14}/></button></p>}<div className="admin-toolbar"><input aria-label="Filter categories" placeholder="Filter by category name" value={query} onChange={event => setQuery(event.target.value)}/><button className="primary" onClick={() => open()}><Plus size={15}/> Add Category</button></div><section className="admin-card"><header><div><h3>Configured Categories</h3><p>Available classifications for incident intake</p></div><span>{filtered.length} categories</span></header><div className="admin-table-wrap"><table><thead><tr><th>Category Name</th><th>Description</th><th>Status</th><th>Action</th></tr></thead><tbody>{loading ? <tr><td colSpan={4}>Loading categories…</td></tr> : filtered.map(item => <tr key={item.categoryId}><td>{item.categoryName}</td><td>{item.description || '—'}</td><td><span className={`admin-chip ${item.isActive ? '' : 'muted'}`}>{item.isActive ? 'Active' : 'Inactive'}</span></td><td><button className="admin-link-button" onClick={() => open(item)}>Edit</button><button className="admin-link-button" onClick={() => void toggle(item)}>{item.isActive ? 'Deactivate' : 'Activate'}</button></td></tr>)}{!loading && filtered.length === 0 && <tr><td colSpan={4}>No categories match.</td></tr>}</tbody></table></div></section>{modal !== false && <div className="admin-modal-backdrop"><form className="admin-modal" onSubmit={save}><header><h3>{modal ? 'Edit Category' : 'Add Category'}</h3><button type="button" onClick={() => setModal(false)} aria-label="Close"><X size={18}/></button></header>{error && <p className="admin-error">{error}</p>}<label>Category name<input required minLength={2} maxLength={100} value={name} onChange={event => setName(event.target.value)}/></label><label>Description<textarea value={description} onChange={event => setDescription(event.target.value)}/></label><label className="admin-checkbox"><input type="checkbox" checked={active} onChange={event => setActive(event.target.checked)}/> Category is active</label><footer><button type="button" onClick={() => setModal(false)}>Cancel</button><button className="primary" type="submit">Save Category</button></footer></form></div>}</section>
}

export function AdminAuditHistory() {
  const [rows, setRows] = useState<AuditRow[]>([])
  const [query, setQuery] = useState('')
  const [loading, setLoading] = useState(true)
  const [page, setPage] = useState(1)
  const [total, setTotal] = useState(0)
  const pageSize = 25
  useEffect(() => {
    let active = true
    setLoading(true)
    api.get('/api/audit-logs', { params: { page, pageSize, search: query.trim() || undefined } })
      .then(response => { if (active) { setRows(response.data.items); setTotal(response.data.total) } })
      .catch(() => { if (active) setRows([]) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [page, pageSize, query])
  const exportCsv = () => { const lines = [['Timestamp UTC','Actor','Entity Type','Entity ID','Action','Access','Details','Correlation ID'], ...rows.map(row => [row.createdAtUtc,row.actorDisplayName || row.actorUserId || 'System',row.entityType,row.entityId,row.action,row.outcome ?? '',row.details ?? '',row.correlationId ?? ''])]; const csv = lines.map(line => line.map(value => `"${String(value).replaceAll('"','""')}"`).join(',')).join('\r\n'); const url = URL.createObjectURL(new Blob([csv],{type:'text/csv;charset=utf-8'})); const anchor = document.createElement('a'); anchor.href=url; anchor.download=`resolveit-audit-history-page-${page}.csv`; anchor.click(); URL.revokeObjectURL(url) }
  const totalPages = Math.ceil(total / pageSize)
  return <section className="admin-page"><div className="admin-page-intro"><h2>Audit History</h2><p>Organization-wide recorded actions with UTC timestamps</p></div><section className="admin-card"><header><div><h3>System Event Stream</h3><p>Audit records are filtered and paginated by the API</p></div><button onClick={exportCsv} disabled={!rows.length}><Download size={15}/> Export Page</button></header><div className="admin-toolbar"><input aria-label="Filter audit history" placeholder="Filter by actor, entity, action, Denied, or correlation ID…" value={query} onChange={event => { setQuery(event.target.value); setPage(1) }}/><span>{total.toLocaleString()} events · UTC</span></div><div className="admin-table-wrap"><table><thead><tr><th>Timestamp (UTC)</th><th>Actor</th><th>Entity</th><th>Action</th><th>Access</th><th>Details</th></tr></thead><tbody>{loading ? <tr><td colSpan={6}>Loading activity…</td></tr> : rows.map(row => <tr key={row.id}><td>{dateText(row.createdAtUtc)}</td><td>{row.actorDisplayName || row.actorUserId || 'System'}</td><td>{row.entityType === 'Incident' ? <Link to={`/incidents/${row.entityId}`}>{row.entityId}</Link> : `${row.entityType} ${row.entityId}`}</td><td>{row.action}</td><td>{row.outcome ? <span className={`admin-chip ${row.outcome === 'Allowed' ? '' : 'muted'}`}>{row.outcome}</span> : '—'}</td><td className="admin-audit-details">{row.details || '—'}{row.correlationId && <button className="admin-link-button" title="Show everything recorded for this request" onClick={() => { setQuery(row.correlationId!); setPage(1) }}>{row.correlationId}</button>}</td></tr>)}{!loading && rows.length === 0 && <tr><td colSpan={6}>No recorded activity matches.</td></tr>}</tbody></table></div><footer className="admin-pagination"><span>Page {page} of {Math.max(totalPages, 1)}</span><button disabled={page <= 1 || loading} onClick={() => setPage(current => current - 1)}>Previous</button><button disabled={page >= totalPages || loading} onClick={() => setPage(current => current + 1)}>Next</button></footer></section></section>
}
