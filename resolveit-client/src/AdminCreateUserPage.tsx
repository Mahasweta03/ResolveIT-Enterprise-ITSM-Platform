import { useEffect, useState, type FormEvent } from 'react'
import { CheckCircle2, CircleAlert, Users, X } from 'lucide-react'
import { api } from './api'
import './admin.css'

type Team = { id: string; name: string; isActive: boolean }
const roleNames: Record<string, string> = { Admin: 'Admin', IncidentManager: 'Manager', SupportEngineer: 'Support Engineer', Requester: 'Employee' }
const initialForm = { displayName: '', email: '', department: '', jobTitle: '', role: 'SupportEngineer', teamId: '', onboardingMethod: 'activationLink', activateImmediately: true }
type CreatedAccount = { displayName: string; employeeId: string; invitationSent: boolean; setupUrl?: string; temporaryPassword?: string; isActive: boolean }

export function AdminCreateUserPage() {
  const [teams, setTeams] = useState<Team[]>([])
  const [form, setForm] = useState(initialForm)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [created, setCreated] = useState<CreatedAccount | null>(null)
  useEffect(() => { api.get('/api/teams').then(response => setTeams(response.data)).catch(() => setError('Support teams could not be loaded.')) }, [])
  const update = (key: keyof typeof initialForm, value: string | boolean) => setForm(current => ({ ...current, [key]: value }))
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (form.role === 'SupportEngineer' && !form.teamId) {
      setError('A support engineer must be assigned to a support team.')
      return
    }
    setSaving(true); setError(''); setCreated(null)
    try {
      const response = await api.post('/api/users', {
        displayName: form.displayName.trim(), email: form.email.trim(),
        department: form.department.trim() || null, jobTitle: form.jobTitle.trim() || null,
        role: form.role, teamId: form.role === 'SupportEngineer' ? form.teamId || null : null,
        onboardingMethod: form.onboardingMethod, activateImmediately: form.activateImmediately,
      })
      setCreated(response.data); setForm(initialForm)
    } catch (requestError) {
      const message = (requestError as { response?: { data?: { message?: string } } }).response?.data?.message
      setError(message || 'Could not provision this account.')
    } finally { setSaving(false) }
  }
  const permissionText: [string, string[]] = form.role === 'Admin'
    ? ['Full administration access across users, roles, system settings, SLA policies, and audit history.', ['Manage users and roles', 'Configure SLA policies and job categories', 'Review audit history']]
    : form.role === 'IncidentManager'
      ? ['Triages organization incidents, assigns work, and monitors support teams.', ['View organization incidents', 'Assign engineers and escalate', 'Monitor team workload']]
      : form.role === 'SupportEngineer'
        ? ['Investigates assigned and team incidents, posts internal work notes, updates status, and resolves eligible incidents.', ['View assigned and team incidents', 'Update status and add internal work notes', 'Resolve assigned incidents']]
        : ['Reports IT issues and tracks personal incident progress.', ['Create incidents and add public comments', 'View personal incident status', 'Reply to public support updates']]
  const reset = () => setForm(initialForm)
  return <section className="admin-page admin-create-layout">
    {error && <p className="admin-error" role="alert">{error}</p>}
    {created && <div className="admin-success" role="status"><span>{created.displayName} was created with employee ID <strong>{created.employeeId}</strong>. {created.temporaryPassword ? <>Temporary password: <strong>{created.temporaryPassword}</strong>. Share it securely with the new user.</> : created.invitationSent ? 'An account setup invitation was sent.' : <>The account setup link is ready to share. {created.setupUrl && <a href={created.setupUrl}>Open setup link</a>}</>}{!created.isActive && ' Account created inactive.'}</span><button type="button" onClick={() => setCreated(null)} aria-label="Dismiss"><X size={14}/></button></div>}
    <section className="admin-card admin-create-card">
      <header><h3>Account Details &amp; Assignment</h3></header>
      <form className="admin-user-form" onSubmit={submit}>
        <label>Full Name<input required maxLength={120} value={form.displayName} onChange={event => update('displayName', event.target.value)}/></label>
        <label>Corporate Email<input required type="email" value={form.email} onChange={event => update('email', event.target.value)}/></label>
        <label>Employee ID<input value="Assigned automatically" readOnly/></label>
        <label>Department<input maxLength={120} value={form.department} onChange={event => update('department', event.target.value)}/></label>
        <label>Job Title<input maxLength={120} value={form.jobTitle} onChange={event => update('jobTitle', event.target.value)}/></label>
        <label>System Role<select value={form.role} onChange={event => { update('role', event.target.value); if (event.target.value !== 'SupportEngineer') update('teamId', '') }}>{Object.entries(roleNames).map(([role,name]) => <option key={role} value={role}>{name}</option>)}</select></label>
        {form.role === 'SupportEngineer' && <label>Assigned Team<select value={form.teamId} onChange={event => update('teamId', event.target.value)}><option value="">Select a team</option>{teams.filter(team => team.isActive).map(team => <option value={team.id} key={team.id}>{team.name}</option>)}</select></label>}
        <fieldset className="admin-onboarding"><legend>Authentication &amp; Onboarding</legend><div className="admin-onboarding-options">
          <label><input type="radio" name="onboarding" checked={form.onboardingMethod === 'activationLink'} onChange={() => update('onboardingMethod','activationLink')}/><span><strong>Send activation link</strong><small>User sets password via time-limited email token</small></span></label>
          <label><input type="radio" name="onboarding" checked={form.onboardingMethod === 'temporaryPassword'} onChange={() => update('onboardingMethod','temporaryPassword')}/><span><strong>Generate temporary password</strong><small>Share password securely; user should change it after first login</small></span></label>
        </div><label className="admin-immediate"><input type="checkbox" checked={form.activateImmediately} onChange={event => update('activateImmediately', event.target.checked)}/> Activate account immediately upon creation</label></fieldset>
        <footer><button type="button" onClick={reset}>Reset Form</button><button className="primary" type="submit" disabled={saving}><Users size={14}/>{saving ? 'Provisioning…' : 'Provision User Account'}</button></footer>
      </form>
    </section>
    <section className="admin-card admin-role-preview" aria-label="Role scope preview"><header><h3>Role Scope Preview</h3><span>{roleNames[form.role]}</span></header><p>{permissionText[0]}</p><ul>{permissionText[1].map(line => <li key={line}><CheckCircle2 size={13}/>{line}</li>)}{form.role !== 'Admin' && <li className="restricted"><CircleAlert size={13}/>{form.role === 'IncidentManager' ? 'Cannot manage users or system configuration' : form.role === 'SupportEngineer' ? 'Cannot modify SLA policies or manage users' : 'Cannot view other users’ incidents or internal notes'}</li>}</ul></section>
  </section>
}
