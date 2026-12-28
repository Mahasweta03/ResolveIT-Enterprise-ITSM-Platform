import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import axios from 'axios'
import { Activity, CircleAlert, CircleCheck, FolderKanban, Mail, Plus, Search, Ticket, UserRound, UsersRound, X } from 'lucide-react'
import type { ReactNode } from 'react'
import { api } from './api'
import './management.css'

type SessionUser = { id: string; displayName: string; email: string; roles?: string[] }
type Team = { id: string; name: string; description: string | null; teamLeadUserId: string | null; isActive: boolean }
type TeamMember = { id: string; displayName: string; email: string; employeeId: string; teamId: string | null; isActive: boolean; emailConfirmed: boolean; department?: string | null; jobTitle?: string | null }
type ManagedUser = TeamMember & { roles: string[] }
type TeamPerformance = { teamId: string; incidents: number; active: number; resolved: number; slaCompliance: number | null }
type IncidentLite = { id: string; ticketNumber: string; createdByUserId: string; assignedToUserId: string | null; status: number }
type ProblemLink = { id: string; incidentId: string }
type Problem = {
  id: string
  title: string
  description: string
  rootCause: string | null
  workaround: string | null
  permanentSolution: string | null
  status: number
  ownerUserId: string | null
  createdAtUtc: string
  updatedAtUtc: string
  incidentLinks: ProblemLink[]
  isApproved: boolean
  sharing: number
}

type ProblemForm = { title: string; description: string; rootCause: string; workaround: string; permanentSolution: string; status: number; ownerUserId: string }

function toProblemForm(problem: Problem): ProblemForm {
  return {
    title: problem.title,
    description: problem.description,
    rootCause: problem.rootCause || '',
    workaround: problem.workaround || '',
    permanentSolution: problem.permanentSolution || '',
    status: problem.status,
    ownerUserId: problem.ownerUserId || ''
  }
}

const roleOptions = ['Admin', 'IncidentManager', 'SupportEngineer', 'Requester']
const roleDisplayNames: Record<string, string> = { Admin: 'Admin', IncidentManager: 'Manager', SupportEngineer: 'Support Engineer', Requester: 'Employee' }
const problemStatuses = ['Identified', 'Investigating', 'Known Error', 'Resolved', 'Closed']

function errorMessage(error: unknown, fallback: string) {
  if (axios.isAxiosError(error)) {
    const data = error.response?.data
    if (typeof data?.message === 'string') return data.message
    const errors = Array.isArray(data) ? data : data?.errors
    if (Array.isArray(errors)) {
      return errors.map(item => typeof item === 'string'
        ? item
        : item?.description || item?.Description || item?.code || item?.Code || String(item)).join(', ')
    }
    if (typeof data === 'string' && data) return data
    return error.message || fallback
  }
  return error instanceof Error ? error.message : fallback
}

async function loadAllIncidents() {
  const first = await api.get('/api/incidents', { params: { status: 'all', page: 1, pageSize: 100 } })
  const pageSize = Number(first.data.pageSize) || 100
  const totalPages = Math.ceil((Number(first.data.total) || 0) / pageSize)
  const remaining = await Promise.all(Array.from({ length: Math.max(0, totalPages - 1) }, (_, index) =>
    api.get('/api/incidents', { params: { status: 'all', page: index + 2, pageSize } })))
  return [ ...(first.data.items || []), ...remaining.flatMap(response => response.data.items || []) ] as IncidentLite[]
}

function initials(name: string) {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]).join('').toUpperCase() || 'U'
}

function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  return <div className="management-overlay">
    <section className="management-modal" role="dialog" aria-modal="true" aria-label={title}>
      <header><div><h2>{title}</h2></div><button className="management-icon-button" type="button" onClick={onClose} aria-label="Close"><X size={18}/></button></header>
      {children}
    </section>
  </div>
}

function InlineError({ message }: { message: string }) {
  return message ? <div className="management-alert management-alert-error"><CircleAlert size={16}/>{message}</div> : null
}

export function TeamManagement({ user }: { user: SessionUser }) {
  const canManage = user.roles?.some(role => role === 'Admin' || role === 'Administrator') ?? false
  const [teams, setTeams] = useState<Team[]>([])
  const [members, setMembers] = useState<Record<string, TeamMember[]>>({})
  const [directory, setDirectory] = useState<ManagedUser[]>([])
  const [performance, setPerformance] = useState<TeamPerformance[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const [modalError, setModalError] = useState('')
  const [memberError, setMemberError] = useState('')
  const [createOpen, setCreateOpen] = useState(false)
  const [manageTeam, setManageTeam] = useState<Team | null>(null)
  const [savingUser, setSavingUser] = useState('')
  const [assignments, setAssignments] = useState<Record<string, string>>({})
  const [selectedTeamMembers, setSelectedTeamMembers] = useState<string[]>([])
  const [manageTeamLead, setManageTeamLead] = useState('')
  const [manageTeamName, setManageTeamName] = useState('')
  const [manageTeamDescription, setManageTeamDescription] = useState('')
  const [manageTeamActive, setManageTeamActive] = useState(true)
  const [teamName, setTeamName] = useState('')
  const [teamDescription, setTeamDescription] = useState('')
  const [teamLeadUserId, setTeamLeadUserId] = useState('')

  const load = useCallback(async () => {
    try {
      const [teamResponse, performanceResponse, userResponse] = await Promise.all([
        api.get('/api/teams'),
        api.get('/api/dashboard/team-performance'),
        canManage ? api.get('/api/users') : Promise.resolve({ data: [] })
      ])
      const currentTeams = teamResponse.data as Team[]
      const membersByTeam = await Promise.all(currentTeams.map(async team => {
        const response = await api.get(`/api/teams/${team.id}/members`)
        return [team.id, response.data as TeamMember[]] as const
      }))
      const userRows = userResponse.data as TeamMember[]
      const usersWithRoles = canManage
        ? await Promise.all(userRows.map(async item => {
          const response = await api.get(`/api/users/${item.id}`)
          return { ...item, roles: response.data.roles as string[] }
        }))
        : []
      setTeams(currentTeams)
      setPerformance(performanceResponse.data as TeamPerformance[])
      setMembers(Object.fromEntries(membersByTeam))
      setDirectory(usersWithRoles)
      setError('')
    } catch (requestError) {
      setError(errorMessage(requestError, 'Could not load teams.'))
    } finally {
      setLoading(false)
    }
  }, [canManage])

  // oxlint-disable-next-line react/set-state-in-effect -- Load server data after the page mounts.
  useEffect(() => { void load() }, [load])

  const createTeam = async (event: FormEvent) => {
    event.preventDefault()
    setModalError('')
    try {
      await api.post('/api/teams', {
        name: teamName.trim(),
        description: teamDescription.trim() || null,
        teamLeadUserId: teamLeadUserId || null,
        isActive: true
      })
      setCreateOpen(false)
      setTeamName('')
      setTeamDescription('')
      setTeamLeadUserId('')
      setSuccess('Support team created.')
      await load()
    } catch (requestError) {
      setModalError(errorMessage(requestError, 'Could not create the support team.'))
    }
  }

  const saveMembership = async (member: ManagedUser) => {
    setSavingUser(member.id)
    setMemberError('')
    try {
      await api.put(`/api/users/${member.id}`, {
        displayName: member.displayName,
        isActive: member.isActive,
        teamId: assignments[member.id] || null,
        department: member.department || null,
        jobTitle: member.jobTitle || null
      })
      setSuccess(`${member.displayName}'s team assignment was updated.`)
      await load()
    } catch (requestError) {
      setMemberError(errorMessage(requestError, 'Could not update this team assignment.'))
    } finally {
      setSavingUser('')
    }
  }

  const saveTeamMembers = async () => {
    if (!manageTeam) return
    setSavingUser('members')
    setMemberError('')
    const eligibleEngineerIds = new Set(directory.filter(member => member.isActive && member.roles.includes('SupportEngineer')).map(member => member.id))
    const current = new Set((members[manageTeam.id] || []).filter(member => member.isActive && eligibleEngineerIds.has(member.id)).map(member => member.id))
    const selected = new Set(selectedTeamMembers)
    try {
      await Promise.all([
        ...[...current].filter(id => !selected.has(id)).map(id => api.delete(`/api/teams/${manageTeam.id}/members/${id}`)),
        ...[...selected].filter(id => !current.has(id)).map(userId => api.post(`/api/teams/${manageTeam.id}/members`, { userId })),
      ])
      setSuccess('Team engineer membership was updated.')
      await load()
    } catch (requestError) {
      setMemberError(errorMessage(requestError, 'Could not save team membership.'))
    } finally { setSavingUser('') }
  }

  const saveTeamLead = async () => {
    if (!manageTeam) return
    setSavingUser('lead')
    setMemberError('')
    try {
      await api.put(`/api/teams/${manageTeam.id}`, { name: manageTeam.name, description: manageTeam.description, teamLeadUserId: manageTeamLead || null, isActive: manageTeam.isActive })
      setSuccess('Team manager was updated.')
      await load()
      setManageTeam(current => current ? { ...current, teamLeadUserId: manageTeamLead || null } : current)
    } catch (requestError) {
      setMemberError(errorMessage(requestError, 'Could not update the team manager.'))
    } finally { setSavingUser('') }
  }

  const saveTeamDetails = async () => {
    if (!manageTeam) return
    setSavingUser('details')
    setMemberError('')
    try {
      await api.put(`/api/teams/${manageTeam.id}`, { name: manageTeamName.trim(), description: manageTeamDescription.trim() || null, teamLeadUserId: manageTeamLead || null, isActive: manageTeamActive })
      setSuccess('Support team details were updated.')
      await load()
      setManageTeam(current => current ? { ...current, name: manageTeamName.trim(), description: manageTeamDescription.trim() || null, isActive: manageTeamActive, teamLeadUserId: manageTeamLead || null } : current)
    } catch (requestError) {
      setMemberError(errorMessage(requestError, 'Could not update this support team.'))
    } finally { setSavingUser('') }
  }

  return <div className="content management-page">
    <div className="management-heading">
      <div><p className="management-eyebrow">ADMINISTRATION / PEOPLE</p><h1>Support Teams</h1><p>Coordinate ownership, workload, and service performance across your teams.</p></div>
      {canManage && <button className="primary management-action" onClick={() => { setModalError(''); setCreateOpen(true) }}><Plus size={17}/> Add Support Team</button>}
    </div>
    {error && <div className="management-alert management-alert-error"><CircleAlert size={17}/>{error}</div>}
    {success && <div className="management-alert management-alert-success"><CircleCheck size={17}/>{success}<button onClick={() => setSuccess('')} aria-label="Dismiss"><X size={15}/></button></div>}
    <div className="management-summary">
      <div><span className="management-summary-icon"><UsersRound size={18}/></span><small>Active teams</small><strong>{teams.filter(team => team.isActive).length}</strong></div>
      <div><span className="management-summary-icon blue"><UserRound size={18}/></span><small>Active members</small><strong>{Object.values(members).flat().filter(member => member.isActive).length}</strong></div>
      <div><span className="management-summary-icon green"><Activity size={18}/></span><small>Open workload</small><strong>{performance.reduce((sum, item) => sum + item.active, 0)}</strong></div>
    </div>
    <div className="management-section-heading"><div><h2>Active Support Teams</h2><p>Workload and SLA performance for the last 30 days</p></div><span>{teams.length} teams</span></div>
    {loading ? <div className="management-loading">Loading teams…</div> : teams.length === 0
      ? <div className="management-empty"><UsersRound size={28}/><strong>No active teams yet</strong><span>Create a support team to start organizing incident ownership.</span></div>
      : <div className="team-card-grid">{teams.map((team, index) => {
        const teamMembers = members[team.id] || []
        const stats = performance.find(item => item.teamId === team.id)
        const lead = directory.find(item => item.id === team.teamLeadUserId)
          || teamMembers.find(item => item.id === team.teamLeadUserId)
        return <article className="team-card" key={team.id}>
          <div className="team-card-top"><span className={`team-symbol team-symbol-${index % 4}`}><UsersRound size={19}/></span><span className="team-active-label"><i/>{team.isActive ? 'Active' : 'Inactive'}</span></div>
          <h3>{team.name}</h3><p className="team-description">{team.description || 'No team description has been added.'}</p>
          <div className="team-lead"><span className="management-avatar">{initials(lead?.displayName || 'Team')}</span><div><small>Team lead</small><strong>{lead?.displayName || 'Not assigned'}</strong></div></div>
          <div className="team-metrics">
            <div><small>Members</small><strong>{teamMembers.filter(member => member.isActive).length}</strong></div>
            <div><small>Open incidents</small><strong>{stats?.active ?? 0}</strong></div>
            <div><small>30-day SLA</small><strong className={stats?.slaCompliance != null && stats.slaCompliance < 90 ? 'text-warning' : ''}>{stats?.slaCompliance == null ? '—' : `${stats.slaCompliance}%`}</strong></div>
          </div>
          {canManage && <button className="team-manage-button" onClick={() => {
            setManageTeam(team)
            setManageTeamLead(team.teamLeadUserId || '')
            setManageTeamName(team.name)
            setManageTeamDescription(team.description || '')
            setManageTeamActive(team.isActive)
            setSelectedTeamMembers((members[team.id] || []).filter(member => member.isActive).map(member => member.id))
          }}>Manage Members <span>→</span></button>}
        </article>
      })}</div>}
    {createOpen && <Modal title="Add Support Team" onClose={() => setCreateOpen(false)}>
      <form className="management-form" onSubmit={createTeam}>
        <InlineError message={modalError}/>
        <label>Team name<input autoFocus required maxLength={120} value={teamName} onChange={event => setTeamName(event.target.value)} placeholder="e.g. Infrastructure Support"/></label>
        <label>Description<textarea value={teamDescription} onChange={event => setTeamDescription(event.target.value)} placeholder="What does this team support?"/></label>
        <label>Team manager or lead<select value={teamLeadUserId} onChange={event => setTeamLeadUserId(event.target.value)}><option value="">No lead assigned</option>{directory.filter(member => member.isActive && member.roles.includes('IncidentManager')).map(member => <option key={member.id} value={member.id}>{member.displayName} · Manager</option>)}</select></label>
        <div className="management-form-actions"><button type="button" onClick={() => setCreateOpen(false)}>Cancel</button><button className="primary" type="submit">Create Team</button></div>
      </form>
    </Modal>}
    {manageTeam && <Modal title={`Manage ${manageTeam.name}`} onClose={() => setManageTeam(null)}>
      <div className="management-member-list"><p>Assign users to this team. A user can belong to one team at a time.</p>
        <InlineError message={memberError}/>
        <label>Team name<input maxLength={120} value={manageTeamName} onChange={event => setManageTeamName(event.target.value)}/></label>
        <label>Description<textarea maxLength={1000} value={manageTeamDescription} onChange={event => setManageTeamDescription(event.target.value)}/></label>
        <label className="management-checkbox"><input type="checkbox" checked={manageTeamActive} onChange={event => setManageTeamActive(event.target.checked)}/> Team is active</label>
        <button disabled={savingUser === 'details' || !manageTeamName.trim()} onClick={() => void saveTeamDetails()}>{savingUser === 'details' ? 'Saving…' : 'Save Team Details'}</button>
        <label>Team manager or lead<select value={manageTeamLead} onChange={event => setManageTeamLead(event.target.value)}><option value="">No lead assigned</option>{directory.filter(member => member.isActive && member.roles.includes('IncidentManager')).map(member => <option key={member.id} value={member.id}>{member.displayName} · Manager</option>)}</select></label>
        <button disabled={savingUser === 'lead' || manageTeamLead === (manageTeam.teamLeadUserId || '')} onClick={() => void saveTeamLead()}>{savingUser === 'lead' ? 'Saving…' : 'Save Team Lead'}</button>
        <h3>Add or remove multiple active Support Engineers</h3>
        {directory.filter(member => member.isActive && member.roles.includes('SupportEngineer')).map(member => <label className="management-checkbox" key={`team-checkbox-${member.id}`}><input type="checkbox" checked={selectedTeamMembers.includes(member.id)} onChange={event => setSelectedTeamMembers(current => event.target.checked ? [...current, member.id] : current.filter(id => id !== member.id))}/>{member.displayName} · {member.email}</label>)}
        <button className="primary" disabled={savingUser === 'members'} onClick={() => void saveTeamMembers()}>{savingUser === 'members' ? 'Saving…' : 'Save Team Members'}</button>
        {directory.filter(member => member.roles.includes('SupportEngineer')).length === 0 ? <div className="management-empty compact">No support engineers are available to assign.</div> : directory.filter(member => member.roles.includes('SupportEngineer')).map(member => <div className="management-member-row" key={member.id}>
          <span className="management-avatar">{initials(member.displayName)}</span><div className="management-member-name"><strong>{member.displayName}</strong><small>{member.roles.join(', ') || 'No role'}</small></div>
          <select aria-label={`Team for ${member.displayName}`} value={assignments[member.id] ?? member.teamId ?? ''} onChange={event => setAssignments(current => ({ ...current, [member.id]: event.target.value }))}>
            <option value="">Unassigned</option>{teams.filter(team => team.isActive).map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
          </select>
          <button disabled={savingUser === member.id || (assignments[member.id] ?? member.teamId ?? '') === (member.teamId ?? '')} onClick={() => void saveMembership(member)}>{savingUser === member.id ? 'Saving…' : 'Save'}</button>
        </div>)}
      </div>
    </Modal>}
  </div>
}

export function UserManagement({ user }: { user: SessionUser }) {
  const canManage = user.roles?.some(role => role === 'Admin' || role === 'Administrator') ?? false
  const [users, setUsers] = useState<ManagedUser[]>([])
  const [teams, setTeams] = useState<Team[]>([])
  const [incidents, setIncidents] = useState<IncidentLite[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const [inviteError, setInviteError] = useState('')
  const [editError, setEditError] = useState('')
  const [query, setQuery] = useState('')
  const [roleFilter, setRoleFilter] = useState('All roles')
  const [inviteOpen, setInviteOpen] = useState(false)
  const [editUser, setEditUser] = useState<ManagedUser | null>(null)
  const [saving, setSaving] = useState(false)
  const [invite, setInvite] = useState({ displayName: '', email: '', department: '', role: 'Requester', teamId: '' })
  const [setupUrl, setSetupUrl] = useState('')
  const [invitingId, setInvitingId] = useState('')
  const [editForm, setEditForm] = useState({ displayName: '', department: '', jobTitle: '', role: 'Requester', teamId: '', isActive: true })

  useEffect(() => {
    const params = new URLSearchParams(window.location.search)
    if (params.get('create') === '1' && canManage) {
      setInviteOpen(true)
      params.delete('create')
      const query = params.toString()
      window.history.replaceState({}, '', `${window.location.pathname}${query ? `?${query}` : ''}`)
    }
  }, [canManage])

  const load = useCallback(async () => {
    try {
      const [userResponse, teamResponse, incidentRows] = await Promise.all([
        api.get('/api/users'),
        api.get('/api/teams'),
        loadAllIncidents()
      ])
      const userRows = userResponse.data as TeamMember[]
      const usersWithRoles = await Promise.all(userRows.map(async item => {
        const response = await api.get(`/api/users/${item.id}`)
        return { ...item, roles: response.data.roles as string[] }
      }))
      setUsers(usersWithRoles)
      setTeams(teamResponse.data as Team[])
      setIncidents(incidentRows)
      setError('')
    } catch (requestError) {
      setError(errorMessage(requestError, 'Could not load users.'))
    } finally {
      setLoading(false)
    }
  }, [])

  // oxlint-disable-next-line react/set-state-in-effect -- Load server data after the page mounts.
  useEffect(() => { void load() }, [load])

  const filteredUsers = useMemo(() => users.filter(item => {
    const matchesText = `${item.displayName} ${item.email} ${item.employeeId}`.toLowerCase().includes(query.toLowerCase())
    return matchesText && (roleFilter === 'All roles' || item.roles.includes(roleFilter))
  }), [users, query, roleFilter])

  const inviteUser = async (event: FormEvent) => {
    event.preventDefault()
    setSaving(true)
    setInviteError('')
    setError('')
    try {
      if (invite.role === 'SupportEngineer' && !invite.teamId) {
        setInviteError('A support engineer must be assigned to a support team.')
        setSaving(false)
        return
      }
      const response = await api.post('/api/users', {
        displayName: invite.displayName.trim(),
        email: invite.email.trim(),
        department: invite.department.trim() || null,
        role: invite.role,
        teamId: invite.teamId || null
      })
      const createdAccount = response.data as { displayName: string; employeeId: string; setupUrl?: string; invitationSent: boolean }
      setSetupUrl(createdAccount.setupUrl || '')
      setInviteOpen(false)
      setInvite({ displayName: '', email: '', department: '', role: 'Requester', teamId: '' })
      setSuccess(`${createdAccount.displayName} was created with employee ID ${createdAccount.employeeId}. ${createdAccount.invitationSent ? 'An account setup invitation was sent.' : 'Share the account setup link with the employee.'}`)
      await load()
    } catch (requestError) {
      setInviteError(errorMessage(requestError, 'Could not invite this user.'))
    } finally {
      setSaving(false)
    }
  }

  const resendInvitation = async (item: ManagedUser) => {
    setInvitingId(item.id)
    setError('')
    setSuccess('')
    setSetupUrl('')
    try {
      const { data } = await api.post(`/api/users/${item.id}/invitation`)
      setSetupUrl(data.setupUrl || '')
      setSuccess(data.invitationSent ? `A new invitation was sent to ${item.email}. Earlier links no longer work.`
        : `A new setup link for ${item.displayName} is ready to share. Earlier links no longer work.`)
    } catch (requestError) {
      setError(errorMessage(requestError, 'Could not send the invitation.'))
    } finally {
      setInvitingId('')
    }
  }

  const openEditor = (item: ManagedUser) => {
    setEditError('')
    setEditUser(item)
    setEditForm({
      displayName: item.displayName,
      department: item.department || '',
      jobTitle: item.jobTitle || '',
      role: item.roles[0] || 'Requester',
      teamId: item.teamId || '',
      isActive: item.isActive
    })
  }

  const saveUser = async (event: FormEvent) => {
    event.preventDefault()
    if (!editUser) return
    setSaving(true)
    setError('')
    if (editForm.role === 'SupportEngineer' && !editForm.teamId) {
      setEditError('A support engineer must be assigned to a support team.')
      setSaving(false)
      return
    }
    try {
      await api.put(`/api/users/${editUser.id}`, {
        displayName: editForm.displayName.trim(),
        isActive: editForm.isActive,
        teamId: editForm.teamId || null,
        department: editForm.department.trim() || null,
        jobTitle: editForm.jobTitle.trim() || null,
        role: editForm.role
      })
    } catch (requestError) {
      setEditError(errorMessage(requestError, 'Could not save this user.'))
      setSaving(false)
      return
    }
    setEditUser(null)
    setSuccess(`${editForm.displayName} was updated.`)
    await load()
    setSaving(false)
  }

  const teamName = (teamId: string | null) => teams.find(team => team.id === teamId)?.name || 'Unassigned'
  const assignedCount = (id: string) => incidents.filter(item => item.assignedToUserId === id).length
  const reportedCount = (id: string) => incidents.filter(item => item.createdByUserId === id).length
  const activeCount = users.filter(item => item.isActive).length

  return <div className="content management-page">
    <div className="management-heading">
      <div><p className="management-eyebrow">ADMINISTRATION / ACCESS</p><h1>Users &amp; Roles</h1><p>Manage user access, team assignments, and support workload.</p></div>
      {canManage && <button className="primary management-action" onClick={() => { setInviteError(''); setInviteOpen(true) }}><Plus size={17}/> Invite User</button>}
    </div>
    {error && <div className="management-alert management-alert-error"><CircleAlert size={17}/>{error}</div>}
    {success && <div className="management-alert management-alert-success"><CircleCheck size={17}/>{success}{setupUrl && <a href={setupUrl}>Open setup link</a>}<button onClick={() => { setSuccess(''); setSetupUrl('') }} aria-label="Dismiss"><X size={15}/></button></div>}
    <div className="management-summary user-summary">
      <div><span className="management-summary-icon"><UsersRound size={18}/></span><small>Total users</small><strong>{users.length}</strong></div>
      <div><span className="management-summary-icon green"><CircleCheck size={18}/></span><small>Active users</small><strong>{activeCount}</strong></div>
      <div><span className="management-summary-icon blue"><Ticket size={18}/></span><small>Assigned incidents</small><strong>{incidents.filter(item => item.assignedToUserId).length}</strong></div>
    </div>
    <div className="user-directory">
      <div className="management-section-heading"><div><h2>User Directory</h2><p>Roles, team assignments, and current workload</p></div><span>{filteredUsers.length} users</span></div>
      <div className="management-toolbar">
        <label className="management-search"><Search size={16}/><input aria-label="Search users" placeholder="Search name, email or employee ID…" value={query} onChange={event => setQuery(event.target.value)}/></label>
        <select aria-label="Filter by role" value={roleFilter} onChange={event => setRoleFilter(event.target.value)}><option>All roles</option>{roleOptions.map(role => <option key={role}>{role}</option>)}</select>
      </div>
      <div className="management-table-scroll"><table className="management-table">
        <thead><tr><th>USER</th><th>EMPLOYEE ID</th><th>ROLE</th><th>TEAM</th><th>WORKLOAD</th><th>STATUS</th>{canManage && <th/>}</tr></thead>
        <tbody>
          {loading ? <tr><td colSpan={canManage ? 7 : 6} className="management-table-state">Loading users…</td></tr>
            : filteredUsers.length === 0 ? <tr><td colSpan={canManage ? 7 : 6} className="management-table-state">No users match these filters.</td></tr>
            : filteredUsers.map(item => <tr key={item.id}>
              <td><div className="user-identity"><span className="management-avatar">{initials(item.displayName)}</span><div><strong>{item.displayName}</strong><small><Mail size={12}/>{item.email}</small></div></div></td>
              <td>{item.employeeId}</td>
              <td><span className={`role-chip role-${(item.roles[0] || 'Requester').toLowerCase()}`}>{roleDisplayNames[item.roles[0] || 'Requester']}</span></td>
              <td>{teamName(item.teamId)}</td>
              <td><span className="workload-value">{assignedCount(item.id) ? `${assignedCount(item.id)} assigned` : `${reportedCount(item.id)} reported`}</span></td>
              <td><span className={`user-status ${item.isActive && item.emailConfirmed ? 'is-active' : ''}`}><i/>{!item.isActive ? 'Inactive' : item.emailConfirmed ? 'Active' : 'Invited'}</span></td>
              {canManage && <td><button className="management-text-button" onClick={() => openEditor(item)}>Edit</button>
                {!item.emailConfirmed && <button className="management-text-button" disabled={invitingId === item.id} onClick={() => void resendInvitation(item)}>{invitingId === item.id ? 'Sending…' : 'Resend invitation'}</button>}</td>}
            </tr>)}
        </tbody>
      </table></div>
    </div>
    {inviteOpen && <Modal title="Invite User" onClose={() => setInviteOpen(false)}>
      <form className="management-form" onSubmit={inviteUser}>
        <InlineError message={inviteError}/>
        <label>Full name<input autoFocus required maxLength={120} value={invite.displayName} onChange={event => setInvite(current => ({ ...current, displayName: event.target.value }))}/></label>
        <label>Email address<input required type="email" value={invite.email} onChange={event => setInvite(current => ({ ...current, email: event.target.value }))}/></label>
        <div className="management-form-grid"><label>Employee ID<input value="Assigned automatically" readOnly/></label><label>Department<input maxLength={120} value={invite.department} onChange={event => setInvite(current => ({ ...current, department: event.target.value }))}/></label></div>
        <div className="management-form-grid">
          <label>Role<select value={invite.role} onChange={event => setInvite(current => ({ ...current, role: event.target.value, teamId: event.target.value === 'SupportEngineer' ? current.teamId : '' }))}>{roleOptions.map(role => <option key={role} value={role}>{roleDisplayNames[role]}</option>)}</select></label>
          {invite.role === 'SupportEngineer' && <label>Team<select required value={invite.teamId} onChange={event => setInvite(current => ({ ...current, teamId: event.target.value }))}><option value="">Select a team</option>{teams.filter(team => team.isActive).map(team => <option key={team.id} value={team.id}>{team.name}</option>)}</select></label>}
        </div>
        <div className="management-form-actions"><button type="button" onClick={() => setInviteOpen(false)}>Cancel</button><button className="primary" disabled={saving} type="submit">{saving ? 'Inviting…' : 'Invite User'}</button></div>
      </form>
    </Modal>}
    {editUser && <Modal title="Edit User" onClose={() => setEditUser(null)}>
      <form className="management-form" onSubmit={saveUser}>
        <InlineError message={editError}/>
        <label>Employee ID<input value={editUser.employeeId} readOnly title="Assigned automatically"/></label>
        <label>Full name<input autoFocus required maxLength={120} value={editForm.displayName} onChange={event => setEditForm(current => ({ ...current, displayName: event.target.value }))}/></label>
        <label>Department<input maxLength={120} value={editForm.department} onChange={event => setEditForm(current => ({ ...current, department: event.target.value }))}/></label>
        <label>Job title<input maxLength={120} value={editForm.jobTitle} onChange={event => setEditForm(current => ({ ...current, jobTitle: event.target.value }))}/></label>
        <label>Role<select value={editForm.role} onChange={event => setEditForm(current => ({ ...current, role: event.target.value, teamId: event.target.value === 'SupportEngineer' ? current.teamId : '' }))}>{roleOptions.map(role => <option key={role} value={role}>{roleDisplayNames[role]}</option>)}</select></label>
        {editForm.role === 'SupportEngineer' && <label>Team<select required value={editForm.teamId} onChange={event => setEditForm(current => ({ ...current, teamId: event.target.value }))}><option value="">Select a team</option>{teams.filter(team => team.isActive).map(team => <option key={team.id} value={team.id}>{team.name}</option>)}</select></label>}
        <label className="management-checkbox"><input type="checkbox" checked={editForm.isActive} onChange={event => setEditForm(current => ({ ...current, isActive: event.target.checked }))}/> Account is active</label>
        <div className="management-form-actions"><button type="button" onClick={() => setEditUser(null)}>Cancel</button><button className="primary" disabled={saving} type="submit">{saving ? 'Saving…' : 'Save Changes'}</button></div>
      </form>
    </Modal>}
  </div>
}

export function ProblemManagement({ user }: { user: SessionUser }) {
  const canEdit = user.roles?.some(role => ['Admin', 'Administrator', 'IncidentManager', 'SupportEngineer'].includes(role)) ?? false
  const canViewUsers = user.roles?.some(role => ['Admin', 'Administrator', 'IncidentManager'].includes(role)) ?? false
  const [problems, setProblems] = useState<Problem[]>([])
  const [incidents, setIncidents] = useState<IncidentLite[]>([])
  const [users, setUsers] = useState<TeamMember[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const [createError, setCreateError] = useState('')
  const [query, setQuery] = useState('')
  const [statusFilter, setStatusFilter] = useState('All statuses')
  const [selectedId, setSelectedId] = useState('')
  const [createOpen, setCreateOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [editForm, setEditForm] = useState<ProblemForm>({ title: '', description: '', rootCause: '', workaround: '', permanentSolution: '', status: 1, ownerUserId: '' })
  const selectedIdRef = useRef('')

  const load = useCallback(async () => {
    try {
      const first = await api.get('/api/problems', { params: { page: 1, pageSize: 100 } })
      const pageSize = Number(first.data.pageSize) || 100
      const totalPages = Math.ceil((Number(first.data.total) || 0) / pageSize)
      const [remaining, incidentRows, usersResponse] = await Promise.all([
        Promise.all(Array.from({ length: Math.max(0, totalPages - 1) }, (_, index) =>
          api.get('/api/problems', { params: { page: index + 2, pageSize } }))),
        loadAllIncidents(),
        canViewUsers ? api.get('/api/users') : Promise.resolve({ data: [] })
      ])
      const records = [ ...(first.data.items || []), ...remaining.flatMap(response => response.data.items || []) ] as Problem[]
      setProblems(records)
      setIncidents(incidentRows)
      setUsers(usersResponse.data as TeamMember[])
      const currentSelection = records.find(problem => problem.id === selectedIdRef.current)
      const nextSelection = currentSelection || records[0]
      selectedIdRef.current = nextSelection?.id || ''
      setSelectedId(selectedIdRef.current)
      if (nextSelection) setEditForm(toProblemForm(nextSelection))
      setError('')
    } catch (requestError) {
      setError(errorMessage(requestError, 'Could not load problem records.'))
    } finally {
      setLoading(false)
    }
  }, [canViewUsers])

  // oxlint-disable-next-line react/set-state-in-effect -- Load server data after the page mounts.
  useEffect(() => { void load() }, [load])

  const visibleProblems = useMemo(() => problems.filter(problem => {
    const matchesText = `${problem.title} ${problem.description}`.toLowerCase().includes(query.toLowerCase())
    const matchesStatus = statusFilter === 'All statuses' || problemStatuses[problem.status] === statusFilter
    return matchesText && matchesStatus
  }), [problems, query, statusFilter])
  const selected = problems.find(problem => problem.id === selectedId) || null
  const incidentById = useMemo(() => new Map(incidents.map(incident => [incident.id, incident])), [incidents])
  const userById = useMemo(() => new Map(users.map(item => [item.id, item.displayName])), [users])
  const statusName = (status: number) => problemStatuses[status] || 'Unknown'
  const linkTicket = (id: string) => incidentById.get(id)?.ticketNumber || id.slice(0, 8).toUpperCase()

  const selectProblem = (problem: Problem) => {
    selectedIdRef.current = problem.id
    setSelectedId(problem.id)
    setEditForm(toProblemForm(problem))
  }

  const createProblem = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = event.currentTarget
    const values = new FormData(form)
    setSaving(true)
    setCreateError('')
    try {
      const response = await api.post('/api/problems', {
        title: String(values.get('title')).trim(),
        description: String(values.get('description')).trim(),
        rootCause: String(values.get('rootCause')).trim() || null,
        workaround: String(values.get('workaround')).trim() || null,
        permanentSolution: String(values.get('permanentSolution')).trim() || null,
        status: Number(values.get('status')),
        ownerUserId: String(values.get('ownerUserId')) || null
      })
      const created = response.data as Problem
      setProblems(current => [created, ...current])
      selectedIdRef.current = created.id
      setSelectedId(created.id)
      setEditForm(toProblemForm(created))
      setCreateOpen(false)
      setSuccess('Problem record created.')
    } catch (requestError) {
      setCreateError(errorMessage(requestError, 'Could not create this problem record.'))
    } finally {
      setSaving(false)
    }
  }

  const saveProblem = async (event: FormEvent) => {
    event.preventDefault()
    if (!selected) return
    setSaving(true)
    setError('')
    try {
      const response = await api.put(`/api/problems/${selected.id}`, {
        title: editForm.title.trim(),
        description: editForm.description.trim(),
        rootCause: editForm.rootCause.trim() || null,
        workaround: editForm.workaround.trim() || null,
        permanentSolution: editForm.permanentSolution.trim() || null,
        status: Number(editForm.status),
        ownerUserId: editForm.ownerUserId || null
      })
      const updated = response.data as Problem
      setProblems(current => current.map(problem => problem.id === updated.id ? { ...problem, ...updated, incidentLinks: problem.incidentLinks } : problem))
      setSuccess('Problem record updated.')
    } catch (requestError) {
      setError(errorMessage(requestError, 'Could not update this problem record.'))
    } finally {
      setSaving(false)
    }
  }

  const shareProblem = async (approved: boolean, sharing: number) => {
    if (!selected) return
    setSaving(true)
    setError('')
    try {
      const { data } = await api.put(`/api/problems/${selected.id}/sharing`, { approved, sharing })
      setProblems(current => current.map(problem => problem.id === data.id ? { ...problem, isApproved: data.isApproved, sharing: data.sharing, updatedAtUtc: data.updatedAtUtc } : problem))
      setSuccess(approved ? 'Problem record approved for AI answers.' : 'Approval removed.')
    } catch (requestError) {
      setError(errorMessage(requestError, 'Could not change the approval.'))
    } finally {
      setSaving(false)
    }
  }

  return <div className="content management-page">
    <div className="management-heading">
      <div><p className="management-eyebrow">SERVICE MANAGEMENT / ROOT CAUSE</p><h1>Problem Management</h1><p>Investigate recurring incidents and track permanent fixes.</p></div>
      {canEdit && <button className="primary management-action" onClick={() => { setCreateError(''); setCreateOpen(true) }}><Plus size={17}/> New Problem Record</button>}
    </div>
    {error && <div className="management-alert management-alert-error"><CircleAlert size={17}/>{error}</div>}
    {success && <div className="management-alert management-alert-success"><CircleCheck size={17}/>{success}<button onClick={() => setSuccess('')} aria-label="Dismiss"><X size={15}/></button></div>}
    <div className="problem-layout">
      <section className="problem-list-panel">
        <div className="problem-list-heading"><div><h2>Problem Records</h2><p>{problems.length} records</p></div><FolderKanban size={19}/></div>
        <label className="management-search problem-search"><Search size={16}/><input aria-label="Search problem records" placeholder="Search problems…" value={query} onChange={event => setQuery(event.target.value)}/></label>
        <select className="problem-status-filter" aria-label="Filter problems by status" value={statusFilter} onChange={event => setStatusFilter(event.target.value)}><option>All statuses</option>{problemStatuses.map(status => <option key={status}>{status}</option>)}</select>
        <div className="problem-list">
          {loading ? <div className="management-table-state">Loading problems…</div>
            : visibleProblems.length === 0 ? <div className="management-empty compact"><FolderKanban size={22}/><strong>No problem records found</strong><span>Adjust your filters or create a problem record.</span></div>
            : visibleProblems.map(problem => <button key={problem.id} className={`problem-list-item ${problem.id === selectedId ? 'selected' : ''}`} onClick={() => selectProblem(problem)}>
              <span className={`problem-status-dot problem-status-${problem.status}`}/><div className="problem-list-item-content"><strong>{problem.title}</strong><small>{problem.incidentLinks.length} linked {problem.incidentLinks.length === 1 ? 'incident' : 'incidents'} <span>·</span> {statusName(problem.status)}</small></div><span className="problem-item-arrow">›</span>
            </button>)}
        </div>
      </section>
      <section className="problem-detail-panel">
        {!selected ? <div className="problem-detail-empty"><FolderKanban size={30}/><strong>Select a problem record</strong><span>Choose a record to review its investigation and resolution.</span></div>
          : <form onSubmit={saveProblem}>
            <div className="problem-detail-heading">
              <div><span className={`problem-status-chip problem-status-chip-${selected.status}`}>{statusName(selected.status)}</span><h2>{selected.title}</h2><p>Problem record · created {new Date(selected.createdAtUtc).toLocaleDateString()}</p></div>
              {canEdit && <button className="primary" type="submit" disabled={saving}>{saving ? 'Saving…' : 'Save Changes'}</button>}
            </div>
            <div className="problem-detail-body">
              <label>Problem description<textarea readOnly={!canEdit} required value={editForm.description} onChange={event => setEditForm(current => ({ ...current, description: event.target.value }))}/></label>
              <div className="problem-detail-grid">
                <label>Root cause<textarea readOnly={!canEdit} placeholder="Document the underlying cause…" value={editForm.rootCause} onChange={event => setEditForm(current => ({ ...current, rootCause: event.target.value }))}/></label>
                <label>Workaround<textarea readOnly={!canEdit} placeholder="Describe the current workaround…" value={editForm.workaround} onChange={event => setEditForm(current => ({ ...current, workaround: event.target.value }))}/></label>
              </div>
              <label>Permanent solution<textarea readOnly={!canEdit} placeholder="Describe the permanent fix…" value={editForm.permanentSolution} onChange={event => setEditForm(current => ({ ...current, permanentSolution: event.target.value }))}/></label>
              <div className="problem-detail-grid problem-meta-grid">
                <label>Status<select disabled={!canEdit} value={editForm.status} onChange={event => setEditForm(current => ({ ...current, status: Number(event.target.value) }))}>{problemStatuses.map((status, index) => <option key={status} value={index}>{status}</option>)}</select></label>
                <label>Owner{canViewUsers
                  ? <select disabled={!canEdit} value={editForm.ownerUserId} onChange={event => setEditForm(current => ({ ...current, ownerUserId: event.target.value }))}><option value="">Unassigned</option>{users.map(item => <option key={item.id} value={item.id}>{item.displayName}</option>)}</select>
                  : <input readOnly value={selected.ownerUserId ? userById.get(selected.ownerUserId) || selected.ownerUserId : 'Unassigned'}/>}</label>
              </div>
              {canViewUsers && <div className="problem-linked-incidents problem-sharing"><div><h3>Use in AI answers</h3></div>
                <p>{selected.isApproved ? `Approved for ${selected.sharing === 1 ? 'all support staff, across teams' : 'managers and admins'}. Changing the content removes the approval.`
                  : selected.status < 2 ? 'Can be approved once the problem is a known error, resolved or closed.' : 'Not approved. AI answers do not use this record.'}</p>
                {selected.status >= 2 && <div className="problem-sharing-actions">
                  {!(selected.isApproved && selected.sharing === 1) && <button type="button" disabled={saving} onClick={() => void shareProblem(true, 1)}>Approve for All Staff</button>}
                  {!(selected.isApproved && selected.sharing === 0) && <button type="button" disabled={saving} onClick={() => void shareProblem(true, 0)}>Approve for Managers</button>}
                  {selected.isApproved && <button type="button" disabled={saving} onClick={() => void shareProblem(false, selected.sharing)}>Remove Approval</button>}
                </div>}
              </div>}
              <div className="problem-linked-incidents"><div><h3>Linked incidents</h3><span>{selected.incidentLinks.length}</span></div>
                {selected.incidentLinks.length === 0 ? <p>No incidents are linked to this problem record.</p>
                  : <div className="problem-ticket-list">{selected.incidentLinks.map(link => <span key={link.id}><Ticket size={14}/>{linkTicket(link.incidentId)}</span>)}</div>}
              </div>
            </div>
          </form>}
      </section>
    </div>
    {createOpen && <Modal title="New Problem Record" onClose={() => setCreateOpen(false)}>
      <form className="management-form" onSubmit={createProblem}>
        <InlineError message={createError}/>
        <label>Problem title<input name="title" autoFocus required maxLength={200} placeholder="Summarize the recurring issue"/></label>
        <label>Description<textarea name="description" required placeholder="Describe the symptoms and scope"/></label>
        <label>Root cause<textarea name="rootCause" placeholder="What is causing the issue?"/></label>
        <label>Workaround<textarea name="workaround" placeholder="Is there a temporary workaround?"/></label>
        <label>Permanent solution<textarea name="permanentSolution" placeholder="What is the long-term fix?"/></label>
        <div className="management-form-grid">
          <label>Status<select name="status" defaultValue="1">{problemStatuses.map((status, index) => <option key={status} value={index}>{status}</option>)}</select></label>
          <label>Owner<select name="ownerUserId" defaultValue=""><option value="">Unassigned</option>{users.map(item => <option key={item.id} value={item.id}>{item.displayName}</option>)}</select></label>
        </div>
        <div className="management-form-actions"><button type="button" onClick={() => setCreateOpen(false)}>Cancel</button><button className="primary" disabled={saving} type="submit">{saving ? 'Creating…' : 'Create Problem'}</button></div>
      </form>
    </Modal>}
  </div>
}
