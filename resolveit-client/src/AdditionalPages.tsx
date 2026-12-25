import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import axios from 'axios'
import { BellRing, CalendarClock, CircleAlert, CircleCheck, Clock3, KeyRound, Mail, Plus, Shield } from 'lucide-react'
import type { ChangeEvent, ReactNode } from 'react'
import { api, getUserTimezone } from './api'
import './additional-pages.css'

type SessionUser = { id: string; displayName: string; email: string; employeeId?: string | null; department?: string | null; roles?: string[] }
type ChangeApproval = { id: string; approverUserId: string; isApproved: boolean; comments: string | null; createdAtUtc: string }
type ChangeRequest = {
  id: string
  title: string
  description: string
  businessJustification: string
  riskAssessment: string
  impactAssessment: string
  implementationPlan: string
  rollbackPlan: string
  plannedStartUtc: string | null
  plannedEndUtc: string | null
  status: number
  requestedByUserId: string
  createdAtUtc: string
  updatedAtUtc: string
  approvals: ChangeApproval[]
}

const changeStatusLabels = ['Draft', 'Awaiting Approval', 'Approved', 'Rejected', 'Scheduled', 'In Progress', 'Completed', 'Cancelled']
const timezones = [
  ['UTC', 'UTC (Coordinated Universal Time)'],
  ['Asia/Kolkata', 'Asia/Kolkata (India Standard Time)'],
  ['America/New_York', 'America/New_York (Eastern Time)'],
  ['Europe/London', 'Europe/London (United Kingdom)']
]

function requestError(error: unknown, fallback: string) {
  if (axios.isAxiosError(error)) {
    const data = error.response?.data
    if (typeof data?.message === 'string') return data.message
    const errors = Array.isArray(data) ? data : data?.errors
    if (Array.isArray(errors)) return errors.map(item => typeof item === 'string' ? item : item?.description || String(item)).join(', ')
    return error.message || fallback
  }
  return error instanceof Error ? error.message : fallback
}

function changeReference(id: string) {
  return `CHG-${id.replace(/-/g, '').slice(0, 6).toUpperCase()}`
}

function scheduleLabel(start: string | null, end: string | null) {
  if (!start) return 'Not scheduled'
  const timezone = getUserTimezone()
  const startLabel = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: timezone }).format(new Date(start))
  const endLabel = end
    ? new Intl.DateTimeFormat(undefined, { timeStyle: 'short', timeZone: timezone }).format(new Date(end))
    : ''
  return `${startLabel}${endLabel ? ` – ${endLabel}` : ''} ${timezone}`
}

function displayDate(value: string) {
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: getUserTimezone() }).format(new Date(value))
}

function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  return <div className="additional-overlay">
    <section className="additional-modal" role="dialog" aria-modal="true" aria-label={title}>
      <header><h2>{title}</h2><button type="button" className="additional-modal-close" onClick={onClose} aria-label="Close">×</button></header>
      {children}
    </section>
  </div>
}

function InlineError({ message }: { message: string }) {
  return message ? <div className="additional-inline-error"><CircleAlert size={15}/>{message}</div> : null
}

export function ChangeManagement({ user }: { user: SessionUser }) {
  const canManage = user.roles?.some(role => role === 'Admin' || role === 'Administrator' || role === 'IncidentManager') ?? false
  const [changes, setChanges] = useState<ChangeRequest[]>([])
  const [selectedId, setSelectedId] = useState('')
  const selectedIdRef = useRef('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const [createOpen, setCreateOpen] = useState(false)
  const [formError, setFormError] = useState('')
  const [saving, setSaving] = useState(false)
  const [action, setAction] = useState('')

  const load = useCallback(async () => {
    try {
      const response = await api.get<ChangeRequest[]>('/api/changes')
      const records = response.data
      setChanges(records)
      const next = records.find(item => item.id === selectedIdRef.current) || records[0]
      selectedIdRef.current = next?.id || ''
      setSelectedId(selectedIdRef.current)
      setError('')
    } catch (loadError) {
      setError(requestError(loadError, 'Could not load change requests.'))
    } finally {
      setLoading(false)
    }
  }, [])

  // oxlint-disable-next-line react/set-state-in-effect -- Load server data after the page mounts.
  useEffect(() => { void load() }, [load])

  const selected = changes.find(item => item.id === selectedId) || null

  const createChange = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    const startValue = String(values.get('plannedStartUtc') || '')
    const endValue = String(values.get('plannedEndUtc') || '')
    const start = startValue ? new Date(startValue) : null
    const end = endValue ? new Date(endValue) : null
    if (start && end && end <= start) {
      setFormError('The planned end must be later than the planned start.')
      return
    }

    setSaving(true)
    setFormError('')
    setError('')
    try {
      await api.post('/api/changes', {
        title: String(values.get('title')).trim(),
        description: String(values.get('description')).trim(),
        businessJustification: String(values.get('businessJustification')).trim(),
        riskAssessment: String(values.get('riskAssessment')).trim(),
        impactAssessment: String(values.get('impactAssessment')).trim(),
        implementationPlan: String(values.get('implementationPlan')).trim(),
        rollbackPlan: String(values.get('rollbackPlan')).trim(),
        plannedStartUtc: start?.toISOString() || null,
        plannedEndUtc: end?.toISOString() || null,
        status: 1
      })
      setCreateOpen(false)
      setSuccess('Change request submitted for approval.')
      await load()
    } catch (saveError) {
      setFormError(requestError(saveError, 'Could not submit this change request.'))
    } finally {
      setSaving(false)
    }
  }

  const decide = async (decision: 'approve' | 'reject') => {
    if (!selected) return
    setAction(`${selected.id}:${decision}`)
    setError('')
    setSuccess('')
    try {
      await api.post(`/api/changes/${selected.id}/${decision}`, JSON.stringify(decision === 'approve' ? 'Approved from ResolveIT' : 'Rejected from ResolveIT'), {
        headers: { 'Content-Type': 'application/json' }
      })
      setSuccess(decision === 'approve' ? 'Change request approved.' : 'Change request rejected.')
      await load()
    } catch (actionError) {
      setError(requestError(actionError, `Could not ${decision} this change request.`))
    } finally {
      setAction('')
    }
  }

  const openCreate = () => {
    setFormError('')
    setCreateOpen(true)
  }

  return <section className="additional-page change-page">
    <div className="additional-page-heading">
      <div><h1>Change Management &amp; Approvals</h1><p>Risk assessment, implementation &amp; rollback plans, and role-based approval workflow</p></div>
      {canManage && <button className="primary additional-primary" onClick={openCreate}><Plus size={15}/> New Change Request</button>}
    </div>
    {error && <div className="additional-banner error-banner"><CircleAlert size={16}/>{error}</div>}
    {success && <div className="additional-banner success-banner"><CircleCheck size={16}/>{success}<button onClick={() => setSuccess('')} aria-label="Dismiss">×</button></div>}
    <div className="change-layout">
      <section className="additional-card change-table-card">
        <div className="additional-card-heading"><div><h2>Change Requests</h2><p>{changes.length} requests</p></div></div>
        <div className="additional-table-scroll"><table className="change-table">
          <thead><tr><th>Change ID</th><th>Summary</th><th>Risk</th><th>Status</th></tr></thead>
          <tbody>{loading
            ? <tr><td className="additional-empty-cell" colSpan={4}>Loading change requests…</td></tr>
            : changes.length === 0
              ? <tr><td className="additional-empty-cell" colSpan={4}>No change requests have been submitted.</td></tr>
              : changes.map(change => <tr key={change.id} className={selectedId === change.id ? 'selected-change-row' : ''} onClick={() => {
                selectedIdRef.current = change.id
                setSelectedId(change.id)
              }}>
                <td><button className="change-id-button" onClick={() => { selectedIdRef.current = change.id; setSelectedId(change.id) }}>{changeReference(change.id)}</button></td>
                <td className="change-summary-cell"><strong>{change.title}</strong><small>{change.description}</small></td>
                <td><span className={`change-risk risk-${change.riskAssessment.toLowerCase().includes('high') ? 'high' : change.riskAssessment.toLowerCase().includes('critical') ? 'critical' : 'normal'}`}>{change.riskAssessment || 'Not assessed'}</span></td>
                <td><span className={`change-status status-${change.status}`}>{changeStatusLabels[change.status] || 'Unknown'}</span></td>
              </tr>)}
          </tbody>
        </table></div>
      </section>
      <section className="additional-card change-detail-card">
        {!selected ? <div className="change-detail-empty"><Shield size={25}/><strong>Select a change request</strong><span>Review its plans and approval status here.</span></div>
          : <>
            <div className="change-detail-top">
              <div><span className="change-reference">{changeReference(selected.id)}</span><span className="change-scheduled">Scheduled: {scheduleLabel(selected.plannedStartUtc, selected.plannedEndUtc)}</span></div>
              <span className={`change-status status-${selected.status}`}>{changeStatusLabels[selected.status] || 'Unknown'}</span>
            </div>
            <div className="change-detail-copy">
              <h3>{selected.title}</h3>
              <p className="change-detail-description">{selected.description}</p>
              <dl>
                <dt>Business Justification</dt><dd>{selected.businessJustification || 'No business justification provided.'}</dd>
                <dt>Risk Assessment</dt><dd>{selected.riskAssessment || 'No risk assessment provided.'}</dd>
                <dt>Impact Assessment</dt><dd>{selected.impactAssessment || 'No impact assessment provided.'}</dd>
                <dt>Implementation Plan</dt><dd>{selected.implementationPlan || 'No implementation plan provided.'}</dd>
                <dt>Rollback Plan</dt><dd>{selected.rollbackPlan || 'No rollback plan provided.'}</dd>
              </dl>
              {selected.approvals.length > 0 && <div className="change-approval-history">
                <h4>Approval history</h4>
                {selected.approvals.map(approval => <p key={approval.id}>{approval.isApproved ? 'Approved' : 'Rejected'} · {displayDate(approval.createdAtUtc)}{approval.comments ? ` · ${approval.comments}` : ''}</p>)}
              </div>}
            </div>
            {canManage && selected.status === 1 && <div className="change-decision-actions">
              <button className="reject-change" disabled={!!action} onClick={() => void decide('reject')}>{action === `${selected.id}:reject` ? 'Rejecting…' : 'Reject'}</button>
              <button className="approve-change" disabled={!!action} onClick={() => void decide('approve')}>{action === `${selected.id}:approve` ? 'Approving…' : 'Approve Change'}</button>
            </div>}
          </>}
      </section>
    </div>
    {createOpen && <Modal title="New Change Request" onClose={() => setCreateOpen(false)}>
      <form className="additional-form" onSubmit={createChange}>
        <InlineError message={formError}/>
        <label>Change title<input autoFocus name="title" required maxLength={200} placeholder="Summarize the planned change"/></label>
        <label>Description<textarea name="description" required placeholder="What is changing?"/></label>
        <label>Business justification<textarea name="businessJustification" required placeholder="Why is this change needed?"/></label>
        <div className="additional-form-columns">
          <label>Risk assessment<textarea name="riskAssessment" required placeholder="Assess change risk"/></label>
          <label>Impact assessment<textarea name="impactAssessment" required placeholder="Describe affected services"/></label>
        </div>
        <label>Implementation plan<textarea name="implementationPlan" required placeholder="List implementation steps"/></label>
        <label>Rollback plan<textarea name="rollbackPlan" required placeholder="Describe how to restore service"/></label>
        <div className="additional-form-columns">
          <label>Planned start<input type="datetime-local" name="plannedStartUtc"/></label>
          <label>Planned end<input type="datetime-local" name="plannedEndUtc"/></label>
        </div>
        <div className="additional-form-actions"><button type="button" onClick={() => setCreateOpen(false)}>Cancel</button><button className="primary" type="submit" disabled={saving}>{saving ? 'Submitting…' : 'Submit for Approval'}</button></div>
      </form>
    </Modal>}
  </section>
}

function getSessionState(expiresAtUtc: string) {
  if (!expiresAtUtc) return { active: false, expires: '' }
  try {
    const expires = new Date(expiresAtUtc)
    if (!Number.isFinite(expires.getTime()) || expires.getTime() <= Date.now()) return { active: false, expires: '' }
    return { active: true, expires: new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: getUserTimezone() }).format(expires) }
  } catch {
    return { active: false, expires: '' }
  }
}

function readTimezone(userId: string) {
  const key = `resolveit-timezone-${userId}`
  try {
    const stored = localStorage.getItem(key)
    if (!stored) return { value: 'UTC', error: '' }
    return timezones.some(([value]) => value === stored)
      ? { value: stored, error: '' }
      : { value: 'UTC', error: 'The saved timezone is not supported. Select a timezone and save again.' }
  } catch {
    return { value: 'UTC', error: 'Browser storage is unavailable; timezone preference cannot be loaded.' }
  }
}

export function UserProfile({ user, onUserUpdate, expiresAtUtc }: { user: SessionUser; onUserUpdate: (user: SessionUser) => void; expiresAtUtc: string }) {
  const initialTimezone = readTimezone(user.id)
  const [displayName, setDisplayName] = useState(user.displayName)
  const [employeeId, setEmployeeId] = useState(user.employeeId || '')
  const [department, setDepartment] = useState(user.department || '')
  const [timezone, setTimezone] = useState(initialTimezone.value)
  const [error, setError] = useState(initialTimezone.error)
  const [success, setSuccess] = useState('')
  const [saving, setSaving] = useState(false)
  const session = getSessionState(expiresAtUtc)
  const role = user.roles?.[0]?.replace('Administrator', 'Admin').replace('IncidentManager', 'Incident Manager').replace('SupportEngineer', 'Support Engineer') || 'User'

  const saveProfile = async (event: FormEvent) => {
    event.preventDefault()
    setSaving(true)
    setError('')
    setSuccess('')
    try {
      const response = await api.put('/api/auth/profile', { displayName: displayName.trim(), employeeId: employeeId.trim() || null, department: department.trim() || null })
      const updatedUser = { ...user, ...response.data }
      onUserUpdate(updatedUser)
      localStorage.setItem(`resolveit-timezone-${user.id}`, timezone)
      setSuccess('Profile and display timezone saved.')
    } catch (saveError) {
      setError(requestError(saveError, 'Could not save your profile.'))
    } finally {
      setSaving(false)
    }
  }

  return <section className="additional-page profile-page">
    <div className="additional-page-heading">
      <div><h1>User Profile</h1><p>Account details, assigned role permissions, and current session status</p></div>
    </div>
    {error && <div className="additional-banner error-banner"><CircleAlert size={16}/>{error}</div>}
    {success && <div className="additional-banner success-banner"><CircleCheck size={16}/>{success}</div>}
    <section className="additional-card profile-summary-card">
      <span className="profile-large-avatar">{user.displayName.split(/\s+/).map(part => part[0]).slice(0, 2).join('').toUpperCase()}</span>
      <div className="profile-summary-copy"><strong>{user.displayName}</strong><span>{user.email} <i>•</i> Role: {role}</span></div>
      <span className={`session-status ${session.active ? '' : 'session-expired'}`}><i/>{session.active ? 'Session Active' : 'Session Expired'}</span>
    </section>
    <form className="additional-card profile-form" onSubmit={saveProfile}>
      <h2>Update Profile &amp; Security</h2>
      <div className="profile-form-columns">
        <label>Full name<input required maxLength={200} value={displayName} onChange={event => setDisplayName(event.target.value)} /></label>
        <label>Employee ID<input maxLength={100} value={employeeId} onChange={event => setEmployeeId(event.target.value)} /></label>
        <label>Department<input maxLength={120} value={department} onChange={event => setDepartment(event.target.value)} /></label>
        <label>Display timezone<select value={timezone} onChange={event => setTimezone(event.target.value)}>{timezones.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
      </div>
      {session.active && <div className="profile-session-detail"><KeyRound size={15}/><span>Session expires {session.expires}</span></div>}
      <div className="profile-form-footer"><button className="primary" type="submit" disabled={saving}>{saving ? 'Saving…' : 'Save Profile'}</button></div>
    </form>
  </section>
}

type SystemPreferences = {
  inAppNotifications: boolean
  emailDigests: boolean
  slaCalendar: 'continuous' | 'business'
  apiRateLimit: number
}

const preferencesKey = 'resolveit-system-preferences-v1'
const defaultPreferences: SystemPreferences = {
  inAppNotifications: true,
  emailDigests: true,
  slaCalendar: 'continuous',
  apiRateLimit: 120
}

function readSystemPreferences() {
  try {
    const raw = localStorage.getItem(preferencesKey)
    if (!raw) return { value: defaultPreferences, error: '' }
    const parsed = JSON.parse(raw) as Partial<SystemPreferences>
    if (
      typeof parsed.inAppNotifications !== 'boolean'
      || typeof parsed.emailDigests !== 'boolean'
      || (parsed.slaCalendar !== 'continuous' && parsed.slaCalendar !== 'business')
      || !Number.isInteger(parsed.apiRateLimit)
      || Number(parsed.apiRateLimit) < 1
      || Number(parsed.apiRateLimit) > 1000
    ) return { value: defaultPreferences, error: 'Saved preferences were invalid. Review the defaults and save to replace them.' }
    return { value: parsed as SystemPreferences, error: '' }
  } catch {
    return { value: defaultPreferences, error: 'Saved preferences could not be read. Review the defaults and save to replace them.' }
  }
}

export function SystemSettings() {
  const initial = readSystemPreferences()
  const [settings, setSettings] = useState<SystemPreferences>(initial.value)
  const [error, setError] = useState(initial.error)
  const [success, setSuccess] = useState('')
  const [saved, setSaved] = useState(false)

  const updateBoolean = (field: 'inAppNotifications' | 'emailDigests', event: ChangeEvent<HTMLInputElement>) => {
    setSettings(current => ({ ...current, [field]: event.target.checked }))
    setSaved(false)
    setSuccess('')
  }

  const saveSettings = (event: FormEvent) => {
    event.preventDefault()
    if (!Number.isInteger(settings.apiRateLimit) || settings.apiRateLimit < 1 || settings.apiRateLimit > 1000) {
      setError('Enter an API rate limit between 1 and 1000 requests per minute.')
      return
    }
    try {
      localStorage.setItem(preferencesKey, JSON.stringify(settings))
      setError('')
      setSaved(true)
      setSuccess('Preferences saved in this browser.')
    } catch (saveError) {
      setError(requestError(saveError, 'Could not save browser preferences.'))
    }
  }

  return <section className="additional-page settings-page">
    <div className="additional-page-heading">
      <div><h1>System Settings</h1><p>Configure notification preferences, SLA calendar display, and API limit preference</p></div>
    </div>
    {error && <div className="additional-banner error-banner"><CircleAlert size={16}/>{error}</div>}
    {success && <div className="additional-banner success-banner"><CircleCheck size={16}/>{success}</div>}
    <form onSubmit={saveSettings}>
      <section className="additional-card settings-card">
        <h2>Real-Time Notifications (SignalR &amp; Email)</h2>
        <label className="settings-toggle-row">
          <span className="settings-toggle-icon"><BellRing size={17}/></span>
          <span className="settings-toggle-copy"><strong>In-app SignalR push alerts</strong><small>Instant notifications for assignments, priority changes, and SLA breaches</small></span>
          <input type="checkbox" checked={settings.inAppNotifications} onChange={event => updateBoolean('inAppNotifications', event)}/>
        </label>
        <label className="settings-toggle-row">
          <span className="settings-toggle-icon mail"><Mail size={17}/></span>
          <span className="settings-toggle-copy"><strong>Email escalation digests</strong><small>Send SMTP alerts when P1/P2 SLA clocks reach 75% threshold</small></span>
          <input type="checkbox" checked={settings.emailDigests} onChange={event => updateBoolean('emailDigests', event)}/>
        </label>
      </section>
      <section className="additional-card settings-card operational-settings">
        <h2>Operational Calendar &amp; Security</h2>
        <div className="settings-control-grid">
          <label><span>SLA calculation calendar</span><span className="settings-input-icon"><CalendarClock size={15}/><select value={settings.slaCalendar} onChange={event => { setSettings(current => ({ ...current, slaCalendar: event.target.value as SystemPreferences['slaCalendar'] })); setSaved(false); setSuccess('') }}><option value="continuous">24x7 Continuous (UTC)</option><option value="business">Business hours (Mon–Fri, UTC)</option></select></span></label>
          <label><span>API rate limit (requests / min)</span><span className="settings-input-icon"><Clock3 size={15}/><input type="number" min={1} max={1000} step={1} required value={settings.apiRateLimit} onChange={event => { setSettings(current => ({ ...current, apiRateLimit: Number(event.target.value) })); setSaved(false); setSuccess('') }}/></span></label>
        </div>
        <div className="settings-save-row"><button type="submit" className="primary additional-primary" disabled={saved}><Shield size={15}/>{saved ? 'Settings Saved' : 'Save System Settings'}</button></div>
      </section>
    </form>
    <p className="settings-local-note">These preferences are saved in this browser only. They do not change server-side email delivery, SLA calculations, or API enforcement.</p>
  </section>
}
