import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { BrowserRouter, Navigate, NavLink, Route, Routes, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import axios from 'axios'
import { CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { Activity, ArrowLeft, Bell, BookOpen, CalendarDays, CheckCircle2, ChevronLeft, ChevronRight, CircleAlert, Clock3, Download, FileBarChart, LayoutDashboard, Lightbulb, ListFilter, LogOut, Plus, Search, Settings, ShieldCheck, Sparkles, Ticket, TrendingUp, Users, Wrench, FolderKanban, RefreshCw } from 'lucide-react'
import type { LucideIcon } from 'lucide-react'
import { api, getUserTimezone } from './api'
import { ChangeManagement, SystemSettings, UserProfile } from './AdditionalPages'
import { ProblemManagement, TeamManagement, UserManagement } from './ManagementPages'
import { Reports } from './Reports'
import { KnowledgeBase } from './KnowledgeBase'
import { Assistant } from './Assistant'
import { Intelligence } from './Intelligence'
import { AiMonitoring } from './AiMonitoring'
import { Investigation } from './Investigation'
import { DemoBadge, SimilarIncidents } from './SimilarIncidents'
import { RequesterDashboard, RequesterIncidents, RequesterIncidentDetail, RequesterProfile, RequesterCreateIncident } from './RequesterPortal'
import { EngineerDashboard, EngineerAssignedIncidents, EngineerTeamIncidents, EngineerPendingTasks, EngineerWorkNotes, EngineerPerformance, EngineerProfile } from './SupportEngineerPortal'
import { ManagerDashboard, ManagerUnassignedIncidents, ManagerAssignmentConsole, ManagerTeamMonitoring, ManagerEscalations, ManagerProfile } from './ManagerPages'
import { AdminAuditHistory, AdminDashboard, AdminJobCategories, AdminRoleManagement } from './AdminPages'
import { AdminCreateUserPage } from './AdminCreateUserPage'
import './manager.css'
import './index.css'
import './dashboard.css'
import './incidents.css'
import './shell.css'

type User = { id: string; displayName: string; email: string; employeeId?: string | null; department?: string | null; mustChangePassword?: boolean; roles?: string[] }
type Incident = {
  id: string
  ticketNumber: string
  title: string
  status: number
  priority: number
  category: string
  createdAtUtc: string
  assignedToDisplayName: string | null
  assignedToUserId: string | null
  teamName: string | null
  resolvedAtUtc: string | null
  resolutionRemainingMinutes: number | null
  slaBreached: boolean
}
type NotificationItem = { id: string; title: string; message: string; isRead: boolean; link: string | null; createdAtUtc: string }
type IncidentDetailsRecord = {
  id: string
  ticketNumber: string
  title: string
  description: string
  category: string
  status: number
  priority: number
  createdByUserId: string
  assignedToUserId: string | null
  teamId: string | null
  createdAtUtc: string
  resolvedAtUtc: string | null
  resolutionSummary: string | null
  application: string | null
  errorMessage: string | null
  rootCause: string | null
  troubleshootingSteps: string | null
  isDemoData: boolean
  sla: {
    responseDeadlineUtc: string
    resolutionDeadlineUtc: string
    responseBreached: boolean
    resolutionBreached: boolean
  } | null
  comments: { id: string; authorUserId: string; body: string; isInternal: boolean; createdAtUtc: string }[]
  history: { id: string; actorUserId: string; action: string; details: string | null; createdAtUtc: string }[]
}
type IncidentSlaDetails = {
  responseDeadlineUtc: string
  resolutionDeadlineUtc: string
  respondedAtUtc: string | null
  resolvedAtUtc: string | null
  responseBreached: boolean
  resolutionBreached: boolean
} | null
type SlaMonitorIncident = {
  incidentId: string
  ticketNumber: string
  title: string
  priority: number
  status: number
  teamName: string | null
  assignedToDisplayName: string | null
  responseDeadlineUtc: string
  resolutionDeadlineUtc: string
  respondedAtUtc: string | null
  resolvedAtUtc: string | null
  responseBreached: boolean
  resolutionBreached: boolean
  responseMinutes: number | null
  escalationTier: string
}
type SlaMonitorData = {
  generatedAtUtc: string
  metrics: {
    responseSlaMet: number | null
    responseEvaluated: number
    resolutionSlaMet: number | null
    resolutionEvaluated: number
    atRisk: number
    activeBreaches: number
    responseBreaches: number
    resolutionBreaches: number
  }
  incidents: SlaMonitorIncident[]
}

const priorityLabels: Record<number, string> = { 1: 'P1 · Critical', 2: 'P2 · High', 3: 'P3 · Medium', 4: 'P4 · Low', 5: 'P5 · Planning' }
const statusLabels: Record<number, string> = { 0: 'New', 1: 'Assigned', 2: 'In Progress', 3: 'Pending', 4: 'Resolved', 5: 'Closed', 6: 'Reopened' }
const priorityLabel = (priority: number) => priorityLabels[priority] ?? String(priority)
const statusLabel = (status: number) => statusLabels[status] ?? String(status)
const formatDetailDate = (value: string) => {
  const date = new Date(value)
  return Number.isNaN(date.getTime()) ? 'Unknown date' : `${new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: getUserTimezone() }).format(date)} ${getUserTimezone()}`
}
const formatDetailTime = (value: string) => {
  const date = new Date(value)
  const timezone = getUserTimezone()
  return Number.isNaN(date.getTime()) ? '' : `${date.toLocaleTimeString('en-GB', { timeZone: timezone, hour: '2-digit', minute: '2-digit' })} ${timezone}`
}
const formatDetailCountdown = (deadline: string | null | undefined, now: number) => {
  if (!deadline) return 'No deadline available'
  const difference = new Date(deadline).getTime() - now
  if (Number.isNaN(difference)) return 'No deadline available'
  const totalMinutes = Math.ceil(Math.abs(difference) / 60000)
  const hours = Math.floor(totalMinutes / 60)
  const minutes = totalMinutes % 60
  const remaining = `${hours ? `${hours}h ` : ''}${minutes}m`
  return difference < 0 ? `${remaining} overdue` : `${remaining} remaining`
}

const allRoles = ['Admin', 'Administrator', 'IncidentManager', 'SupportEngineer', 'Requester']
const operationalRoles = ['Admin', 'Administrator', 'IncidentManager']
const internalRoles = [...operationalRoles, 'SupportEngineer']
const hasAnyRole = (user: User, allowed: string[]) => (user.roles ?? []).some(role => allowed.includes(role))
const canCreateIncident = (user: User) => hasAnyRole(user, ['Admin', 'Administrator', 'IncidentManager', 'Requester'])

const nav = [
  { to: '/', label: 'Dashboard', icon: LayoutDashboard, roles: allRoles },
  { to: '/incidents', label: 'Incidents', icon: Ticket, roles: allRoles },
  { to: '/sla', label: 'SLA Monitor', icon: ShieldCheck, roles: internalRoles },
  { to: '/problems', label: 'Problems', icon: FolderKanban, roles: operationalRoles },
  { to: '/changes', label: 'Changes', icon: RefreshCw, roles: operationalRoles },
  { to: '/teams', label: 'Teams', icon: Users, roles: [...operationalRoles, 'SupportEngineer'] },
  { to: '/users', label: 'Users', icon: Wrench, roles: operationalRoles },
  { to: '/sla/policies', label: 'SLA Policies', icon: ShieldCheck, roles: internalRoles },
  { to: '/reports', label: 'Reports', icon: FileBarChart, roles: operationalRoles },
  { to: '/intelligence', label: 'AI Intelligence', icon: Lightbulb, roles: internalRoles },
  { to: '/assistant', label: 'AI Assistant', icon: Sparkles, roles: allRoles },
  { to: '/knowledge', label: 'Knowledge Base', icon: BookOpen, roles: allRoles },
]

function AccessDenied() {
  return <section className="empty"><h2>Access denied</h2><p>Your role does not have permission to open this page.</p></section>
}

function RoleRoute({ user, roles, children }: { user: User; roles: string[]; children: React.ReactNode }) {
  return hasAnyRole(user, roles) ? <>{children}</> : <AccessDenied />
}

function Login({ onLogin }: { onLogin: (user: User, expiresAtUtc: string) => void }) {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    try {
      const { data } = await api.post('/api/auth/login', { email, password })
      onLogin(data.user, data.expiresAtUtc)
      navigate('/')
    } catch { setError('Invalid email or password') }
  }
  return <div className="login-page"><form className="login-card" onSubmit={submit}>
    <div className="brand-mark">R</div><h1>ResolveIT</h1><p>IT Service Management</p>
    <label>Email<input type="email" value={email} onChange={e => setEmail(e.target.value)} required /></label>
    <label>Password<input type="password" value={password} onChange={e => setPassword(e.target.value)} required /></label>
    {error && <div className="error">{error}</div>}
    <a className="login-recovery-link" href="/forgot-password">Forgot password?</a>
    <button className="primary" type="submit">Sign in</button>
  </form></div>
}

function ForgotPassword() {
  const [email, setEmail] = useState('')
  const [message, setMessage] = useState('')
  const [resetUrl, setResetUrl] = useState('')
  const [error, setError] = useState('')
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    setMessage('')
    setResetUrl('')
    try {
      const { data } = await api.post('/api/auth/forgot-password', { email })
      setMessage(data.message)
      if (data.developmentResetUrl) setResetUrl(data.developmentResetUrl)
    } catch (requestError) {
      const responseMessage = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof responseMessage === 'string' ? responseMessage : 'Password recovery could not be started. Try again later.')
    }
  }
  return <div className="login-page"><form className="login-card" onSubmit={submit}>
    <div className="brand-mark">R</div><h1>Reset password</h1><p>Enter your account email. If it matches an active account, we will send recovery instructions.</p>
    <label>Email<input type="email" autoComplete="email" value={email} onChange={event => setEmail(event.target.value)} required /></label>
    {error && <div className="error" role="alert">{error}</div>}
    {message && <div className="success" role="status">{message}</div>}
    {resetUrl && <a href={resetUrl}>Continue to password reset</a>}
    <button className="primary" type="submit">Send instructions</button>
    <a className="login-recovery-link" href="/">Back to sign in</a>
  </form></div>
}

function PasswordSetup({ mode }: { mode: 'setup' | 'reset' }) {
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const [password, setPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  const [success, setSuccess] = useState('')
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    if (password !== confirmPassword) { setError('The passwords do not match.'); return }
    const userId = searchParams.get('userId')
    const token = searchParams.get('token')
    if (!userId || !token) { setError('This link is incomplete or invalid. Request a new one.'); return }
    setSaving(true)
    try {
      const endpoint = mode === 'setup' ? '/api/auth/setup-password' : '/api/auth/reset-password'
      const { data } = await api.post(endpoint, { userId, token, password })
      setSuccess(data.message)
    } catch (requestError) {
      const responseMessage = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof responseMessage === 'string' ? responseMessage : 'Password could not be set. Request a new link.')
    } finally { setSaving(false) }
  }
  return <div className="login-page"><form className="login-card" onSubmit={submit}>
    <div className="brand-mark">R</div><h1>{mode === 'setup' ? 'Set up your account' : 'Choose a new password'}</h1>
    <p>Use at least 12 characters with upper and lower case letters, a number, and a symbol.</p>
    <label>New password<input type="password" autoComplete="new-password" minLength={12} value={password} onChange={event => setPassword(event.target.value)} required /></label>
    <label>Confirm password<input type="password" autoComplete="new-password" minLength={12} value={confirmPassword} onChange={event => setConfirmPassword(event.target.value)} required /></label>
    {error && <div className="error" role="alert">{error}</div>}
    {success && <div className="success" role="status">{success}<button type="button" onClick={() => navigate('/')}>Go to sign in</button></div>}
    {!success && <button className="primary" type="submit" disabled={saving}>{saving ? 'Saving…' : 'Save password'}</button>}
  </form></div>
}

function RequiredPasswordChange({ onLogout }: { onLogout: () => void }) {
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  const [done, setDone] = useState(false)
  const submit = async (event: FormEvent) => {
    event.preventDefault(); setError('')
    if (newPassword !== confirmPassword) { setError('The new passwords do not match.'); return }
    setSaving(true)
    try { await api.post('/api/auth/change-password', { currentPassword, newPassword }); setDone(true) }
    catch (requestError) {
      const responseMessage = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof responseMessage === 'string' ? responseMessage : 'Password could not be updated.')
    } finally { setSaving(false) }
  }
  return <div className="login-page"><form className="login-card" onSubmit={submit}><div className="brand-mark">R</div><h1>Change your password</h1><p>Your temporary password must be replaced before you can continue.</p>
    {!done ? <><label>Temporary password<input type="password" autoComplete="current-password" value={currentPassword} onChange={event => setCurrentPassword(event.target.value)} required/></label><label>New password<input type="password" autoComplete="new-password" minLength={12} value={newPassword} onChange={event => setNewPassword(event.target.value)} required/></label><label>Confirm new password<input type="password" autoComplete="new-password" minLength={12} value={confirmPassword} onChange={event => setConfirmPassword(event.target.value)} required/></label>{error && <div className="error" role="alert">{error}</div>}<button className="primary" type="submit" disabled={saving}>{saving ? 'Updating…' : 'Update Password'}</button></> : <div className="success" role="status">Password updated. Sign in with your new password.<button type="button" onClick={onLogout}>Continue to sign in</button></div>}
  </form></div>
}

function getPageHeading(pathname: string, user: User) {
  if (pathname === '/') {
    if (hasAnyRole(user, ['Admin', 'Administrator'])) return { title: 'System Administration Dashboard', subtitle: 'Directory health, global SLA governance, and audit telemetry' }
    if (hasAnyRole(user, ['IncidentManager']) && !hasAnyRole(user, ['Admin','Administrator'])) return { title: 'Incident Operations Dashboard', subtitle: 'Live triage queue, SLA risk alerts, and team workload' }
    if (hasAnyRole(user, ['Requester'])) return { title: 'My Support Portal', subtitle: 'Report IT issues and track live resolution progress' }
    if (hasAnyRole(user, ['SupportEngineer'])) return { title: 'Engineer Workbench', subtitle: 'Platform Engineering · Assigned queue & active SLA countdowns' }
    return { title: 'Executive & SLA Dashboard', subtitle: 'Live operational telemetry across your organization' }
  }
  if (pathname === '/engineer/tasks') return { title: 'Pending Tasks', subtitle: 'Diagnostic and remediation actions linked to active incidents' }
  if (pathname === '/engineer/notes') return { title: 'Internal Work Notes', subtitle: 'Technical diagnostics and root-cause logs hidden from requesters' }
  if (pathname === '/engineer/performance') return { title: 'My Performance', subtitle: 'Personal SLA compliance and resolution metrics' }
  if (pathname === '/manager/unassigned') return { title: 'Unassigned Incidents', subtitle: 'Incoming triage queue awaiting team and engineer assignment' }
  if (pathname === '/manager/assignments') return { title: 'Incident Assignment Console', subtitle: 'Route unassigned tickets and rebalance overloaded engineers' }
  if (pathname === '/manager/escalations') return { title: 'Escalation Queue', subtitle: 'SLA-breached and high-risk incidents requiring intervention' }
  if (pathname === '/incidents') return hasAnyRole(user, ['Requester'])
    ? { title: 'My Incidents', subtitle: 'Track your reported IT issues, SLA targets, and engineer updates' }
    : hasAnyRole(user, ['SupportEngineer'])
      ? { title: 'My Assigned Incidents', subtitle: 'Platform Engineering · Active queue assigned to you' }
      : hasAnyRole(user, ['IncidentManager'])
        ? { title: 'Incident List & Triage Queue', subtitle: 'Filter incidents by status, priority, team, and SLA state' }
      : { title: 'Incidents', subtitle: 'Track, filter, and triage service requests across the organization' }
  if (pathname === '/incidents/new') return hasAnyRole(user, ['Requester'])
    ? { title: 'Report New Incident', subtitle: 'Submit a technical issue to IT support with automatic SLA routing' }
    : { title: 'Create Incident', subtitle: 'Report a service issue and start SLA tracking' }
  if (pathname.startsWith('/incidents/')) return hasAnyRole(user, ['Requester'])
    ? { title: 'My Incidents', subtitle: 'Track your reported incident and support conversation' }
    : { title: 'Incident Details', subtitle: 'Review incident status, ownership, activity, and service targets' }
  if (pathname === '/sla') return { title: 'SLA Monitor', subtitle: 'Monitor response and resolution targets, at-risk work, and active breaches' }
  if (pathname === '/sla/policies') return { title: 'SLA Policies', subtitle: 'Configure response targets and resolution deadlines by priority' }
  if (pathname === '/problems') return { title: 'Problem Management', subtitle: 'Investigate recurring incidents and track permanent fixes' }
  if (pathname === '/changes') return { title: 'Change Management & Approvals', subtitle: 'Review change requests, risk assessments, and approval activity' }
  if (pathname === '/teams') return hasAnyRole(user, ['SupportEngineer'])
    ? { title: 'Team Incidents', subtitle: 'Platform Engineering · Shared team queue & unassigned escalations' }
    : hasAnyRole(user, ['IncidentManager'])
      ? { title: 'Team Monitoring', subtitle: 'Live support team capacity, SLA compliance, and engineer utilization' }
      : { title: 'Support Teams', subtitle: 'Coordinate ownership, workload, and service performance' }
  if (pathname === '/users') return { title: 'Users & Roles', subtitle: 'Manage user access, team assignments, and support workload' }
  if (pathname === '/reports') return { title: 'ITSM Analytics & Reports', subtitle: 'Exportable executive reports across incidents, SLA compliance, and service delivery' }
  if (pathname === '/profile') return hasAnyRole(user, ['Requester'])
    ? { title: 'My Profile', subtitle: 'Manage your employee details, notification alerts, and account security' }
    : hasAnyRole(user, ['SupportEngineer'])
      ? { title: 'Engineer Profile', subtitle: 'Platform Engineering · Shift schedule, escalation alerts, and security' }
      : hasAnyRole(user, ['IncidentManager'])
        ? { title: 'Manager Profile', subtitle: 'Incident Operations · Escalation thresholds and account security' }
        : { title: 'User Profile', subtitle: 'Account details, preferences, and active session management' }
  if (pathname === '/intelligence') return { title: 'AI Intelligence', subtitle: 'Recurring issues, causes and proven solutions in the incidents you have access to' }
  if (pathname.startsWith('/assistant')) return { title: 'AI Knowledge Assistant', subtitle: 'Answers with sources from the knowledge you have access to' }
  if (pathname === '/knowledge') return { title: 'Knowledge Base', subtitle: 'Support documents, guides, and procedures' }
  if (pathname === '/settings') return { title: 'System Settings', subtitle: 'Manage your application and display preferences' }
  if (pathname === '/admin/roles') return { title: 'Role Management', subtitle: 'Review role membership and effective access policies' }
  if (pathname === '/admin/create-user') return { title: 'Create User', subtitle: 'Provision a new employee or IT support account' }
  if (pathname === '/admin/job-categories') return { title: 'Incident Categories', subtitle: 'Configure incident classification and support routing' }
  if (pathname === '/admin/ai-monitoring') return { title: 'AI Monitoring', subtitle: 'Use, speed, failures and feedback of the AI features' }
  if (pathname === '/admin/audit') return { title: 'Audit History', subtitle: 'Recorded incident activity and ticket changes' }
  return { title: 'ResolveIT', subtitle: 'IT Service Management' }
}

function Shell({ user, onLogout, children }: { user: User; onLogout: () => void; children: React.ReactNode }) {
  const navigate = useNavigate()
  const location = useLocation()
  const [globalSearch, setGlobalSearch] = useState('')
  const [activeIncidentCount, setActiveIncidentCount] = useState<number | null>(null)
  const [unreadNotificationCount, setUnreadNotificationCount] = useState<number | null>(null)
  const [notifications, setNotifications] = useState<NotificationItem[]>([])
  const [notificationsOpen, setNotificationsOpen] = useState(false)
  const [notificationsLoading, setNotificationsLoading] = useState(false)
  const [notificationsError, setNotificationsError] = useState('')
  const [engineerPendingCount, setEngineerPendingCount] = useState<number | null>(null)
  const [managerUnassignedCount, setManagerUnassignedCount] = useState<number | null>(null)
  const [managerEscalationCount, setManagerEscalationCount] = useState<number | null>(null)
  const heading = getPageHeading(location.pathname, user)
  const requesterOnly = hasAnyRole(user, ['Requester']) && !hasAnyRole(user, operationalRoles) && !hasAnyRole(user, ['SupportEngineer'])
  const engineerOnly = hasAnyRole(user, ['SupportEngineer']) && !hasAnyRole(user, operationalRoles) && !hasAnyRole(user, ['Requester'])
  const managerOnly = hasAnyRole(user, ['IncidentManager']) && !hasAnyRole(user, ['Admin','Administrator'])
  const adminOnly = hasAnyRole(user, ['Admin', 'Administrator'])
  const requesterDetailRoute = requesterOnly && location.pathname.startsWith('/incidents/') && location.pathname !== '/incidents/new'

  const refreshNotifications = async () => {
    setNotificationsLoading(true)
    setNotificationsError('')
    try {
      const response = await api.get('/api/notifications')
      const items = response.data as NotificationItem[]
      setNotifications(items)
      setUnreadNotificationCount(items.filter(item => !item.isRead).length)
    } catch (error) {
      console.error('Unable to load notifications.', error)
      setNotificationsError('Notifications could not be loaded. Try again.')
    } finally {
      setNotificationsLoading(false)
    }
  }

  const openNotification = async (item: NotificationItem) => {
    if (!item.isRead) {
      try {
        await api.patch(`/api/notifications/${item.id}/read`)
        setNotifications(current => current.map(notification =>
          notification.id === item.id ? { ...notification, isRead: true } : notification))
        setUnreadNotificationCount(current => current === null ? current : Math.max(0, current - 1))
      } catch (error) {
        console.error('Unable to mark the notification as read.', error)
        setNotificationsError('The notification could not be marked as read.')
        return
      }
    }
    setNotificationsOpen(false)
    if (item.link) navigate(item.link)
  }

  useEffect(() => {
    if (location.pathname === '/incidents')
      setGlobalSearch(new URLSearchParams(location.search).get('search') ?? '')
  }, [location.pathname, location.search])

  useEffect(() => {
    let active = true
    api.get('/api/incidents', { params: { status: 'active', page: 1, pageSize: 1 } })
      .then(response => { if (active) setActiveIncidentCount(Number(response.data.total) || 0) })
      .catch(error => { if (active) console.error('Unable to load the active incident count.', error) })
    api.get('/api/notifications')
      .then(response => {
        if (active) {
          const items = response.data as NotificationItem[]
          setNotifications(items)
          setUnreadNotificationCount(items.filter(item => !item.isRead).length)
        }
      })
      .catch(error => { if (active) console.error('Unable to load the notification count.', error) })
    if (hasAnyRole(user, ['SupportEngineer']))
      api.get('/api/engineer/tasks').then(response => {
        if (active) setEngineerPendingCount((response.data as { isCompleted: boolean }[]).filter(item => !item.isCompleted).length)
      }).catch(error => { if (active) console.error('Unable to load the pending task count.', error) })
    if (managerOnly)
      api.get('/api/incidents', { params: { status: 'active', page: 1, pageSize: 100 } }).then(response => {
        const items = response.data.items as { assignedToUserId: string | null; slaBreached: boolean }[]
        if (active) { setManagerUnassignedCount(items.filter(item => !item.assignedToUserId).length); setManagerEscalationCount(items.filter(item => item.slaBreached).length) }
      }).catch(error => { if (active) console.error('Unable to load manager queue counts.', error) })
    return () => { active = false }
  }, [user.id, managerOnly])

  const submitSearch = (event: FormEvent) => {
    event.preventDefault()
    const query = globalSearch.trim()
    navigate(query ? `/incidents?search=${encodeURIComponent(query)}` : '/incidents')
  }

  const roleLabel = user.roles?.[0]?.replace('Administrator', 'Admin').replace('IncidentManager', 'Incident Manager').replace('SupportEngineer', 'Support Engineer') ?? 'User'
  const userInitials = user.displayName.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]).join('').toUpperCase() || 'U'

  return <div className={`shell${requesterOnly ? ' requester-shell' : ''}${engineerOnly ? ' engineer-shell' : ''}${managerOnly ? ' manager-shell' : ''}${adminOnly ? ' admin-shell' : ''}${requesterDetailRoute ? ' requester-detail-shell' : ''}`}>
    <aside>
      <div className="brand">
        <span className="brand-mark"><ShieldCheck size={19}/></span>
        <span className="brand-copy"><strong>ResolveIT</strong><small>{requesterOnly ? 'Employee Support' : engineerOnly ? 'Engineer Workbench' : managerOnly ? 'Incident Operations' : adminOnly ? 'Admin Console' : 'ITSM &amp; SLA Platform'}</small></span>
      </div>
      <nav>
        {adminOnly ? <><span className="nav-section">Overview</span>
          <NavLink to="/" end><LayoutDashboard size={17}/><span className="nav-label">Dashboard</span></NavLink>
          <NavLink to="/incidents"><Ticket size={17}/><span className="nav-label">All Incidents</span>{activeIncidentCount !== null && activeIncidentCount > 0 && <span className="nav-badge">{activeIncidentCount}</span>}</NavLink>
          <NavLink to="/sla/policies"><ShieldCheck size={17}/><span className="nav-label">SLA Management</span></NavLink>
          <NavLink to="/reports"><FileBarChart size={17}/><span className="nav-label">Reports &amp; Analytics</span></NavLink>
          <span className="nav-section">Directory &amp; Access</span>
          <NavLink to="/users"><Users size={17}/><span className="nav-label">User Management</span></NavLink>
          <NavLink to="/admin/create-user"><Plus size={17}/><span className="nav-label">Create User</span></NavLink>
          <NavLink to="/admin/roles"><ShieldCheck size={17}/><span className="nav-label">Role Management</span></NavLink>
          <NavLink to="/teams"><Users size={17}/><span className="nav-label">Team Management</span></NavLink>
          <NavLink to="/admin/job-categories"><FolderKanban size={17}/><span className="nav-label">Incident Categories</span></NavLink>
          <span className="nav-section">Governance</span>
          <NavLink to="/intelligence"><Lightbulb size={17}/><span className="nav-label">AI Intelligence</span></NavLink>
          <NavLink to="/assistant"><Sparkles size={17}/><span className="nav-label">AI Assistant</span></NavLink>
          <NavLink to="/knowledge"><BookOpen size={17}/><span className="nav-label">Knowledge Base</span></NavLink>
          <NavLink to="/settings"><Settings size={17}/><span className="nav-label">System Settings</span></NavLink>
          <NavLink to="/admin/ai-monitoring"><TrendingUp size={17}/><span className="nav-label">AI Monitoring</span></NavLink>
          <NavLink to="/admin/audit"><Activity size={17}/><span className="nav-label">Audit History</span></NavLink>
          <NavLink to="/profile"><Users size={17}/><span className="nav-label">Profile</span></NavLink>
        </> : managerOnly ? <><span className="nav-section">Queue &amp; Triage</span>
          <NavLink to="/" end><LayoutDashboard size={17}/><span className="nav-label">Dashboard</span></NavLink>
          <NavLink to="/incidents"><Ticket size={17}/><span className="nav-label">All Incidents</span></NavLink>
          <NavLink to="/manager/unassigned"><CircleAlert size={17}/><span className="nav-label">Unassigned Incidents</span>{managerUnassignedCount!==null&&managerUnassignedCount>0&&<span className="nav-badge manager-unassigned-badge">{managerUnassignedCount}</span>}</NavLink>
          <NavLink to="/manager/assignments"><Users size={17}/><span className="nav-label">Incident Assignment</span></NavLink>
          <span className="nav-section">Monitoring</span>
          <NavLink to="/teams"><Users size={17}/><span className="nav-label">Team Monitoring</span></NavLink>
          <NavLink to="/sla"><ShieldCheck size={17}/><span className="nav-label">SLA Monitoring</span></NavLink>
          <NavLink to="/manager/escalations"><CircleAlert size={17}/><span className="nav-label">Escalations</span>{managerEscalationCount!==null&&managerEscalationCount>0&&<span className="nav-badge">{managerEscalationCount}</span>}</NavLink>
          <NavLink to="/reports"><FileBarChart size={17}/><span className="nav-label">Reports</span></NavLink>
          <NavLink to="/intelligence"><Lightbulb size={17}/><span className="nav-label">AI Intelligence</span></NavLink>
          <NavLink to="/assistant"><Sparkles size={17}/><span className="nav-label">AI Assistant</span></NavLink>
          <NavLink to="/knowledge"><BookOpen size={17}/><span className="nav-label">Knowledge Base</span></NavLink>
          <NavLink to="/profile"><Users size={17}/><span className="nav-label">Profile</span></NavLink>
        </> : engineerOnly ? <><span className="nav-section">My Queue</span>
          <NavLink to="/" end><LayoutDashboard size={17}/><span className="nav-label">Dashboard</span></NavLink>
          <NavLink to="/incidents"><Ticket size={17}/><span className="nav-label">My Assigned Incidents</span>{activeIncidentCount !== null && activeIncidentCount > 0 && <span className="nav-badge engineer-nav-badge">{activeIncidentCount}</span>}</NavLink>
          <NavLink to="/teams"><Users size={17}/><span className="nav-label">Team Incidents</span></NavLink>
          <NavLink to="/engineer/tasks"><Wrench size={17}/><span className="nav-label">Pending Tasks</span>{engineerPendingCount !== null && engineerPendingCount > 0 && <span className="nav-badge engineer-task-badge">{engineerPendingCount}</span>}</NavLink>
          <NavLink to="/engineer/notes"><FileBarChart size={17}/><span className="nav-label">Work Notes</span></NavLink>
          <NavLink to="/intelligence"><Lightbulb size={17}/><span className="nav-label">AI Intelligence</span></NavLink>
          <NavLink to="/assistant"><Sparkles size={17}/><span className="nav-label">AI Assistant</span></NavLink>
          <NavLink to="/knowledge"><BookOpen size={17}/><span className="nav-label">Knowledge Base</span></NavLink>
          <span className="nav-section">Personal</span>
          <NavLink to="/engineer/performance"><TrendingUp size={17}/><span className="nav-label">My Performance</span></NavLink>
          <NavLink to="/profile"><Users size={17}/><span className="nav-label">Profile</span></NavLink>
        </> : requesterOnly ? <><span className="nav-section">Self service</span>
          <NavLink to="/" end><LayoutDashboard size={17}/><span className="nav-label">Dashboard</span></NavLink>
          <NavLink to="/incidents/new"><Plus size={17}/><span className="nav-label">Create Incident</span></NavLink>
          <NavLink to="/incidents"><Ticket size={17}/><span className="nav-label">My Incidents</span>{activeIncidentCount !== null && activeIncidentCount > 0 && <span className="nav-badge requester-nav-badge">{activeIncidentCount}</span>}</NavLink>
          <NavLink to="/assistant"><Sparkles size={17}/><span className="nav-label">AI Assistant</span></NavLink>
          <NavLink to="/knowledge"><BookOpen size={17}/><span className="nav-label">Knowledge Base</span></NavLink>
          <NavLink to="/profile"><Users size={17}/><span className="nav-label">Profile</span></NavLink>
        </> : <><span className="nav-section">Operations</span>
          {nav.slice(0, 5).filter(item => hasAnyRole(user, item.roles)).map(({ to, label, icon: Icon }) => <NavLink key={to} to={to} end={to === '/' || to === '/sla'}>
            <Icon size={17}/><span className="nav-label">{label}</span>
            {to === '/incidents' && activeIncidentCount !== null && activeIncidentCount > 0 && <span className="nav-badge">{activeIncidentCount}</span>}
          </NavLink>)}
          <span className="nav-section">Administration</span>
          {nav.slice(5).filter(item => hasAnyRole(user, item.roles)).map(({ to, label, icon: Icon }) => <NavLink key={to} to={to} end={to === '/' || to === '/sla'}>
            <Icon size={17}/><span className="nav-label">{label}</span>
          </NavLink>)}
        </>}
      </nav>
      <div className="sidebar-footer">
        <button className="sidebar-user-button" type="button" onClick={() => navigate('/profile')} aria-label="Open user profile">
          <span className="sidebar-avatar">{userInitials}</span>
          <span className="sidebar-user-copy"><strong>{user.displayName}</strong><small>{requesterOnly ? `${roleLabel} · ${user.department || 'Employee'}` : roleLabel}</small></span>
        </button>
        {requesterOnly || engineerOnly || managerOnly
          ? <button className="sidebar-settings-button" type="button" onClick={onLogout} aria-label="Log out" title="Log out"><LogOut size={15}/></button>
          : hasAnyRole(user, ['Admin', 'Administrator']) && <button className="sidebar-settings-button" type="button" onClick={() => navigate('/settings')} aria-label="Open settings" title="Settings"><Settings size={17}/></button>}
      </div>
    </aside>
    <main>
      <header className="app-header">
        <div className="app-page-heading"><h1>{heading.title}</h1><p>{heading.subtitle}</p></div>
        <div className="app-header-actions">
          <form className="search" onSubmit={submitSearch}>
            <button type="submit" aria-label="Search"><Search size={17}/></button>
            <input aria-label="Search incidents" placeholder={requesterOnly ? 'Search my tickets…' : engineerOnly ? 'Search my INC-XXXX…' : managerOnly ? 'Search INC-XXXX, engineer…' : 'Search INC-XXXX, title, engineer...'} value={globalSearch} onChange={event => setGlobalSearch(event.target.value)}/>
          </form>
          <div className="notification-container">
            <button className="notification-button" type="button" aria-label="Notifications" title="Notifications"
              aria-expanded={notificationsOpen} aria-controls="notification-popover"
              onClick={() => {
                const nextOpen = !notificationsOpen
                setNotificationsOpen(nextOpen)
                if (nextOpen) void refreshNotifications()
              }}>
              <Bell size={17}/>
              {unreadNotificationCount !== null && unreadNotificationCount > 0 && <span className="notification-badge">{unreadNotificationCount}</span>}
            </button>
            {notificationsOpen && <div className="notification-popover" id="notification-popover" role="dialog" aria-label="Recent notifications">
              <div className="notification-popover-header">
                <strong>Notifications</strong>
                <button type="button" onClick={() => void refreshNotifications()}>Refresh</button>
              </div>
              {notificationsError && <p className="notification-error" role="alert">{notificationsError}</p>}
              {notificationsLoading ? <p className="notification-empty">Loading notifications…</p> :
                notifications.length === 0 ? <p className="notification-empty">You’re all caught up.</p> :
                  <div className="notification-list">{notifications.map(item =>
                    <button className={`notification-item${item.isRead ? '' : ' is-unread'}`} key={item.id} type="button"
                      onClick={() => void openNotification(item)}>
                      <span className="notification-item-title">{item.title}</span>
                      <span className="notification-item-message">{item.message}</span>
                      <span className="notification-item-date">{new Date(item.createdAtUtc).toLocaleString()}</span>
                    </button>)}</div>}
            </div>}
          </div>
          {adminOnly ? <button className="primary header-create-button" type="button" onClick={() => navigate('/admin/create-user')}><Users size={14}/> Create User</button> : engineerOnly ? <button className="primary header-create-button engineer-log-note-button" type="button" onClick={() => navigate('/engineer/notes')}><FileBarChart size={14}/> Log Work Note</button> : managerOnly && location.pathname !== '/incidents' ? <button className="primary header-create-button" type="button" onClick={() => navigate('/manager/assignments')}><Users size={14}/> Assign Incident</button> : canCreateIncident(user) && <button className="primary header-create-button" type="button" onClick={() => navigate('/incidents/new')}><Plus size={16}/> Create Incident</button>}
          {!engineerOnly && !managerOnly && <button className="shell-logout-button" type="button" title="Logout" aria-label="Logout" onClick={onLogout}><LogOut size={16}/></button>}
        </div>
      </header>
      <div className="content">{children}</div>
    </main>
  </div>
}

type DashboardSummary = {
  total: number
  open: number
  inProgress: number
  resolved: number
  critical: number
  slaBreached: number
  slaCompliance: number | null
  unassigned: number
  activeEngineers: number
}
type TrendPoint = { date: string; created: number; resolved: number }
type QueueItem = { priority: string; priorityValue: number; responseMinutes: number; resolutionMinutes: number; count: number }
type WatchlistItem = { id: string; ticketNumber: string; title: string; category: string; priority: string; priorityValue: number; status: string; assignedTo: string; resolutionRemainingMinutes: number | null }
type TeamPerformance = { teamId: string; teamName: string; incidents: number; active: number; resolved: number; averageResolutionHours: number | null; slaCompliance: number | null }
type DashboardTeam = { id: string; name: string }

const initialSummary: DashboardSummary = {
  total: 0, open: 0, inProgress: 0, resolved: 0, critical: 0, slaBreached: 0,
  slaCompliance: null, unassigned: 0, activeEngineers: 0,
}

function localDateValue(date: Date) {
  return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 10)
}

function getDashboardRange(period: string, customFrom: string, customTo: string) {
  const end = new Date()
  const start = new Date(end)
  if (period === 'today') start.setHours(0, 0, 0, 0)
  else if (period === '7d') start.setDate(start.getDate() - 6)
  else if (period === '30d') start.setDate(start.getDate() - 29)
  else if (customFrom) {
    const parsedFrom = new Date(`${customFrom}T00:00:00`)
    if (!Number.isNaN(parsedFrom.getTime())) start.setTime(parsedFrom.getTime())
    if (customTo) {
      const parsedTo = new Date(`${customTo}T23:59:59.999`)
      if (!Number.isNaN(parsedTo.getTime())) end.setTime(parsedTo.getTime())
    }
  }
  return { fromUtc: start.toISOString(), toUtc: end.toISOString() }
}

function formatSlaDuration(minutes: number) {
  if (minutes < 60) return `${minutes}m`
  const hours = Math.floor(minutes / 60)
  const remainingMinutes = minutes % 60
  return remainingMinutes === 0 ? `${hours}h` : `${hours}h ${remainingMinutes}m`
}

function formatRemaining(minutes: number | null) {
  if (minutes === null) return 'No SLA'
  if (minutes <= 0) return `-${formatSlaDuration(Math.abs(minutes))} overdue`
  return formatSlaDuration(minutes)
}

function Dashboard() {
  const [period, setPeriod] = useState('30d')
  const [customFrom, setCustomFrom] = useState(() => localDateValue(new Date(Date.now() - 6 * 86400000)))
  const [customTo, setCustomTo] = useState(() => localDateValue(new Date()))
  const [teamId, setTeamId] = useState('')
  const [priorityFilter, setPriorityFilter] = useState('')
  const [summary, setSummary] = useState(initialSummary)
  const [trends, setTrends] = useState<TrendPoint[]>([])
  const [queue, setQueue] = useState<QueueItem[]>([])
  const [watchlist, setWatchlist] = useState<WatchlistItem[]>([])
  const [performance, setPerformance] = useState<TeamPerformance[]>([])
  const [teams, setTeams] = useState<DashboardTeam[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const range = useMemo(() => getDashboardRange(period, customFrom, customTo), [period, customFrom, customTo])

  useEffect(() => {
    let active = true
    const params = {
      ...range,
      teamId: teamId || undefined,
      priority: priorityFilter || undefined,
    }
    setLoading(true)
    setError('')
    Promise.all([
      api.get('/api/dashboard/summary', { params }),
      api.get('/api/dashboard/trends', { params }),
      api.get('/api/dashboard/priority-queue', { params }),
      api.get('/api/dashboard/critical-watchlist', { params }),
      api.get('/api/dashboard/team-performance', { params }),
      api.get('/api/teams'),
    ]).then(([summaryResponse, trendResponse, queueResponse, watchlistResponse, performanceResponse, teamsResponse]) => {
      if (!active) return
      setSummary({ ...initialSummary, ...summaryResponse.data })
      setTrends(trendResponse.data)
      setQueue(queueResponse.data)
      setWatchlist(watchlistResponse.data)
      setPerformance(performanceResponse.data)
      setTeams(teamsResponse.data)
    }).catch(() => {
      if (active) setError('Dashboard data could not be loaded. Check the API connection and try again.')
    }).finally(() => {
      if (active) setLoading(false)
    })
    return () => { active = false }
  }, [range.fromUtc, range.toUtc, teamId, priorityFilter])

  const exportCsv = () => {
    const rows = [
      ['Report', 'ResolveIT Executive & SLA Dashboard'],
      ['Period start (UTC)', range.fromUtc],
      ['Period end (UTC)', range.toUtc],
      [],
      ['Metric', 'Value'],
      ['Total incidents', summary.total],
      ['Open incidents', summary.open],
      ['In progress', summary.inProgress],
      ['Resolved', summary.resolved],
      ['Critical (P1)', summary.critical],
      ['SLA breached', summary.slaBreached],
      ['SLA compliance (%)', summary.slaCompliance ?? 'No data'],
      [],
      ['Priority', 'Active queue', 'Response SLA (minutes)', 'Resolution SLA (minutes)'],
      ...queue.map(item => [priorityLabels[item.priorityValue], item.count, item.responseMinutes, item.resolutionMinutes]),
    ]
    const csv = rows.map(row => row.map(value => `"${String(value ?? '').replaceAll('"', '""')}"`).join(',')).join('\r\n')
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    const anchor = document.createElement('a')
    anchor.href = url
    anchor.download = 'resolveit-dashboard.csv'
    anchor.click()
    URL.revokeObjectURL(url)
  }

  const activeQueueTotal = queue.reduce((total, item) => total + item.count, 0)
  const largestQueue = Math.max(1, ...queue.map(item => item.count))
  const updatedAt = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit', timeZone: getUserTimezone() }).format(new Date())

  return <section className="executive-dashboard">
    <div className="executive-heading">
      <div>
        <h1>Executive &amp; SLA Dashboard</h1>
        <p>Live operational telemetry across your organization <span>·</span> Updated today at {updatedAt} UTC</p>
      </div>
      <div className="dashboard-live"><span/> Live data</div>
    </div>

    <div className="dashboard-toolbar">
      <div className="period-tabs" aria-label="Dashboard date range">
        {[['today', 'Today'], ['7d', 'Last 7 days'], ['30d', 'Last 30 days'], ['custom', 'Custom range']].map(([value, label]) =>
          <button key={value} className={period === value ? 'selected' : ''} aria-pressed={period === value} onClick={() => setPeriod(value)}>
            {value === 'custom' && <CalendarDays size={14}/>} {label}
          </button>)}
      </div>
      {period === 'custom' && <div className="custom-dates">
        <label><span>From</span><input aria-label="Start date" type="date" value={customFrom} max={customTo} onChange={event => setCustomFrom(event.target.value)}/></label>
        <label><span>To</span><input aria-label="End date" type="date" value={customTo} min={customFrom} onChange={event => setCustomTo(event.target.value)}/></label>
      </div>}
      <div className="dashboard-filters">
        <select aria-label="Filter by team" value={teamId} onChange={event => setTeamId(event.target.value)}>
          <option value="">All Teams ({teams.length})</option>
          {teams.map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
        </select>
        <select aria-label="Filter by priority" value={priorityFilter} onChange={event => setPriorityFilter(event.target.value)}>
          <option value="">All Priorities</option>
          {[1, 2, 3, 4, 5].map(value => <option key={value} value={value}>{priorityLabels[value]}</option>)}
        </select>
        <button className="export-button" onClick={exportCsv}><Download size={15}/> Export CSV</button>
      </div>
    </div>

    {error && <div className="error dashboard-error">{error}</div>}
    <div className="executive-kpis">
      <MetricCard label="Total Incidents" value={summary.total.toLocaleString()} note="Created in selected period" icon={Ticket} tone="blue"/>
      <MetricCard label="Open Incidents" value={summary.open.toLocaleString()} note={`${summary.unassigned} unassigned`} icon={CircleAlert} tone="slate"/>
      <MetricCard label="In Progress" value={summary.inProgress.toLocaleString()} note={`${summary.activeEngineers} engineers assigned`} icon={Users} tone="violet"/>
      <MetricCard label="Resolved" value={summary.resolved.toLocaleString()} note="Resolved and closed" icon={CheckCircle2} tone="green"/>
      <MetricCard label="Critical (P1)" value={summary.critical.toLocaleString()} note="Requires priority attention" icon={CircleAlert} tone="red"/>
      <MetricCard label="SLA Breached" value={summary.slaBreached.toLocaleString()} note={summary.slaCompliance === null ? 'No SLA data yet' : `${summary.slaCompliance}% SLA compliance`} icon={Activity} tone="amber"/>
    </div>

    <div className="dashboard-main-grid">
      <section className="dashboard-panel trends-panel">
        <PanelHeading title="Incident Volume & Resolution Trends" subtitle="Daily created and resolved incidents in the selected period" icon={TrendingUp}/>
        <div className="trend-meta">
          <span><i className="legend-created"/>Created</span>
          <span><i className="legend-resolved"/>Resolved</span>
          <strong><ShieldCheck size={15}/>{summary.slaCompliance === null ? '—' : `${summary.slaCompliance}%`} <small>SLA Compliance</small></strong>
        </div>
        <div className="executive-chart">
          {trends.some(point => point.created > 0 || point.resolved > 0) ? <ResponsiveContainer width="100%" height="100%">
            <LineChart data={trends} margin={{ top: 10, right: 12, bottom: 0, left: -18 }}>
              <CartesianGrid stroke="#e9eef5" strokeDasharray="3 4" vertical={false}/>
              <XAxis dataKey="date" tickFormatter={value => new Date(value).toLocaleDateString(undefined, { month: 'short', day: '2-digit', timeZone: getUserTimezone() })} tickLine={false} axisLine={false} tick={{ fill: '#8190a4', fontSize: 11 }} minTickGap={22}/>
              <YAxis allowDecimals={false} tickLine={false} axisLine={false} tick={{ fill: '#8190a4', fontSize: 11 }}/>
              <Tooltip labelFormatter={value => new Date(String(value)).toLocaleDateString(undefined, { timeZone: getUserTimezone() })} contentStyle={{ borderRadius: 9, border: '1px solid #e8edf4' }}/>
              <Line type="monotone" dataKey="created" name="Created" stroke="#2563eb" strokeWidth={2.5} dot={false} activeDot={{ r: 4 }}/>
              <Line type="monotone" dataKey="resolved" name="Resolved" stroke="#16a16a" strokeWidth={2.5} dot={false} activeDot={{ r: 4 }}/>
            </LineChart>
          </ResponsiveContainer> : <div className="chart-empty">{loading ? 'Loading trend data...' : 'No incident activity in this period'}</div>}
        </div>
      </section>

      <section className="dashboard-panel queue-panel">
        <PanelHeading title="Active Queue by Priority" subtitle={`${activeQueueTotal.toLocaleString()} open incidents mapped to SLA tiers`} icon={ListFilter}/>
        <div className="queue-list">
          {queue.map(item => <div className={`queue-item priority-${item.priorityValue}`} key={item.priorityValue}>
            <div className="queue-item-label"><span>{priorityLabels[item.priorityValue]}</span><b>{item.count}</b></div>
            <div className="queue-progress"><span style={{ width: `${Math.max(item.count ? 4 : 0, (item.count / largestQueue) * 100)}%` }}/></div>
            <small>{formatSlaDuration(item.responseMinutes)} response / {formatSlaDuration(item.resolutionMinutes)} resolution</small>
          </div>)}
        </div>
        <div className="queue-footer">{summary.open} Open / pending <span/> {summary.inProgress} In progress</div>
      </section>

      <section className="dashboard-panel watchlist-panel">
        <PanelHeading title="Critical & SLA Watchlist" subtitle="Highest-priority incidents requiring immediate attention" icon={CircleAlert} action={<NavLink to="/incidents">View all incidents</NavLink>}/>
        <div className="watchlist-table-wrap">
          <table className="watchlist-table"><thead><tr><th>Ticket</th><th>Incident</th><th>Priority</th><th>SLA Clock</th></tr></thead>
            <tbody>{watchlist.map(item => <tr key={item.id}>
              <td><NavLink to={`/incidents/${item.id}`}>{item.ticketNumber}</NavLink></td>
              <td><strong>{item.title}</strong><small>{item.category} · {item.assignedTo}</small></td>
              <td><span className={`priority-pill priority-pill-${item.priorityValue}`}>{priorityLabels[item.priorityValue]}</span></td>
              <td className={item.resolutionRemainingMinutes !== null && item.resolutionRemainingMinutes <= 0 ? 'sla-overdue' : 'sla-remaining'}>{formatRemaining(item.resolutionRemainingMinutes)}</td>
            </tr>)}
            {!watchlist.length && <tr><td className="empty-table" colSpan={4}>{loading ? 'Loading watchlist...' : 'No active P1 or P2 incidents'}</td></tr>}</tbody>
          </table>
        </div>
      </section>

      <section className="dashboard-panel performance-panel">
        <PanelHeading title="Team Performance" subtitle="Selected-period SLA compliance and time to resolve" icon={Users} action={<NavLink to="/teams">All teams</NavLink>}/>
        <div className="team-performance-list">
          {performance.map(team => <div className="team-performance-row" key={team.teamId}>
            <div><strong>{team.teamName}</strong><small>{team.active} active · {team.averageResolutionHours === null ? 'No resolutions yet' : `${team.averageResolutionHours}h avg. resolution`}</small></div>
            <span className={`compliance-pill ${team.slaCompliance === null ? 'compliance-empty' : team.slaCompliance < 90 ? 'compliance-warning' : ''}`}>{team.slaCompliance === null ? 'No SLA data' : `${team.slaCompliance}% SLA`}</span>
          </div>)}
          {!performance.length && <div className="panel-empty">{loading ? 'Loading team performance...' : 'No teams or team incidents in this period'}</div>}
        </div>
      </section>
    </div>
  </section>
}

function MetricCard({ label, value, note, icon: Icon, tone }: { label: string; value: string; note: string; icon: LucideIcon; tone: string }) {
  return <article className={`executive-metric metric-${tone}`}>
    <div className="metric-topline"><span>{label}</span><Icon size={16}/></div>
    <div className="metric-value-row"><strong>{value}</strong><small>{note}</small></div>
  </article>
}

function PanelHeading({ title, subtitle, icon: Icon, action }: { title: string; subtitle: string; icon: LucideIcon; action?: React.ReactNode }) {
  return <div className="panel-heading">
    <div className="panel-title-row"><h2>{title}</h2><Icon size={16}/>{action && <span className="panel-action">{action}</span>}</div>
    <p>{subtitle}</p>
  </div>
}

function Incidents() {
  const navigate = useNavigate()
  const location = useLocation()
  const [searchParams] = useSearchParams()
  const [items, setItems] = useState<Incident[]>([])
  const [teams, setTeams] = useState<DashboardTeam[]>([])
  const [selectedIds, setSelectedIds] = useState<string[]>([])
  const [page, setPage] = useState(1)
  const [pageSize] = useState(10)
  const [total, setTotal] = useState(0)
  const [status, setStatus] = useState('active')
  const [priority, setPriority] = useState('')
  const [teamId, setTeamId] = useState('')
  const [slaState, setSlaState] = useState('')
  const [sort, setSort] = useState('slaDeadline')
  const [appliedSearch, setAppliedSearch] = useState(() => searchParams.get('search') ?? '')
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState('')
  const [assignOpen, setAssignOpen] = useState(false)
  const [assignmentTeamId, setAssignmentTeamId] = useState('')
  const [assigning, setAssigning] = useState(false)
  const [actionError, setActionError] = useState('')
  const [actionMessage, setActionMessage] = useState('')

  useEffect(() => {
    setAppliedSearch(searchParams.get('search') ?? '')
    setPage(1)
  }, [searchParams])

  useEffect(() => {
    api.get('/api/teams')
      .then(r => setTeams(r.data))
      .catch(() => setActionError('Unable to load team options.'))
  }, [])

  useEffect(() => {
    let active = true
    setLoading(true)
    setLoadError('')
    setSelectedIds([])
    api.get('/api/incidents', {
      params: {
        page,
        pageSize,
        status,
        priority: priority || undefined,
        teamId: teamId || undefined,
        slaState: slaState || undefined,
        sort,
        search: appliedSearch || undefined,
      },
    })
      .then(r => {
        if (!active) return
        setItems(r.data.items)
        setTotal(r.data.total)
      })
      .catch(() => setLoadError('Unable to load incidents. Please refresh or try again.'))
      .finally(() => setLoading(false))
    return () => { active = false }
  }, [page, pageSize, status, priority, teamId, slaState, sort, appliedSearch])

  const totalPages = Math.max(1, Math.ceil(total / pageSize))
  const firstItem = total === 0 ? 0 : (page - 1) * pageSize + 1
  const lastItem = Math.min(page * pageSize, total)
  const pageWindowStart = Math.max(1, Math.min(page - 1, totalPages - 2))
  const allVisibleSelected = items.length > 0 && items.every(item => selectedIds.includes(item.id))

  const changeFilter = (setter: (value: string) => void) => (event: React.ChangeEvent<HTMLSelectElement>) => {
    setter(event.target.value)
    setPage(1)
    setActionError('')
    setActionMessage('')
  }

  const toggleIncident = (id: string) => {
    setSelectedIds(current => current.includes(id) ? current.filter(selected => selected !== id) : [...current, id])
    setActionError('')
    setActionMessage('')
  }

  const toggleVisibleIncidents = () => {
    setSelectedIds(allVisibleSelected ? [] : items.map(item => item.id))
    setActionError('')
    setActionMessage('')
  }

  const assignTeam = async (event: FormEvent) => {
    event.preventDefault()
    if (!assignmentTeamId || selectedIds.length === 0) return
    setAssigning(true)
    setActionError('')
    setActionMessage('')
    try {
      await api.patch('/api/incidents/assign-team', {
        incidentIds: selectedIds,
        teamId: assignmentTeamId,
      })
      const selectedTeam = teams.find(team => team.id === assignmentTeamId)
      setItems(current => current.map(item => selectedIds.includes(item.id)
        ? { ...item, teamName: selectedTeam?.name ?? null, status: item.status === 0 ? 1 : item.status }
        : item))
      setActionMessage(`Assigned ${selectedIds.length} incident${selectedIds.length === 1 ? '' : 's'} to ${selectedTeam?.name ?? 'the selected team'}.`)
      setSelectedIds([])
      setAssignOpen(false)
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setActionError(typeof message === 'string' ? message : 'Could not assign the selected incidents. Please try again.')
    } finally {
      setAssigning(false)
    }
  }

  return <>
    <div className="page-title"><div><h1>Incident List &amp; Triage Queue</h1><p>{total.toLocaleString()} {status === 'active' ? 'active ' : ''}incidents · Filter by priority, status, team, or SLA state</p></div></div>
    {location.state?.createdTicketNumber && <div className="success-message">Incident {location.state.createdTicketNumber} was created.</div>}
    {loadError && <div className="error">{loadError}</div>}
    {actionError && <div className="error">{actionError}</div>}
    {actionMessage && <div className="success-message">{actionMessage}</div>}
    <div className="incident-filter-panel">
      <label><span>Status</span><select aria-label="Filter by status" value={status} onChange={changeFilter(setStatus)}>
        <option value="active">All Active</option><option value="all">All Statuses</option>
        <option value="0">New</option><option value="1">Assigned</option><option value="2">In Progress</option>
        <option value="3">Pending</option><option value="4">Resolved</option><option value="5">Closed</option>
      </select></label>
      <label><span>Priority</span><select aria-label="Filter by priority" value={priority} onChange={changeFilter(setPriority)}>
        <option value="">All Priorities</option>{[1,2,3,4,5].map(value => <option key={value} value={value}>{priorityLabel(value)}</option>)}
      </select></label>
      <label><span>Team</span><select aria-label="Filter by team" value={teamId} onChange={changeFilter(setTeamId)}>
        <option value="">All Teams</option>{teams.map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
      </select></label>
      <label><span>SLA State</span><select aria-label="Filter by SLA state" value={slaState} onChange={changeFilter(setSlaState)}>
        <option value="">All SLA States</option><option value="onTrack">On track</option><option value="atRisk">At risk</option><option value="breached">Breached</option>
      </select></label>
      <label className="incident-sort"><span>Sort</span><select aria-label="Sort incidents" value={sort} onChange={changeFilter(setSort)}>
        <option value="slaDeadline">SLA deadline (soonest)</option><option value="priority">Priority (highest)</option>
        <option value="newest">Created (newest)</option><option value="oldest">Created (oldest)</option>
      </select></label>
      <div className="selection-actions"><span>{selectedIds.length ? `${selectedIds.length} selected` : ''}</span>
        <button type="button" disabled={!selectedIds.length || !teams.length} onClick={() => { setAssignmentTeamId(teamId || ''); setAssignOpen(true) }}>Assign team</button>
      </div>
    </div>

    {assignOpen && <div className="dialog-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget && !assigning) setAssignOpen(false) }}>
      <form className="assign-dialog" role="dialog" aria-modal="true" aria-labelledby="assign-team-title" onSubmit={assignTeam}>
        <h2 id="assign-team-title">Assign selected incidents</h2>
        <p>Assign {selectedIds.length} incident{selectedIds.length === 1 ? '' : 's'} to a support team.</p>
        <label>Team<select required aria-label="Select team to assign" value={assignmentTeamId} onChange={event => setAssignmentTeamId(event.target.value)}>
          <option value="" disabled>Select a team</option>{teams.map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
        </select></label>
        <div className="assign-dialog-actions"><button type="button" disabled={assigning} onClick={() => setAssignOpen(false)}>Cancel</button><button className="primary" type="submit" disabled={assigning || !assignmentTeamId}>{assigning ? 'Assigning...' : 'Assign team'}</button></div>
      </form>
    </div>}

    <div className="incident-table-card">
      <div className="incident-table-wrap"><table className="incident-triage-table"><thead><tr>
        <th className="select-column"><input type="checkbox" aria-label="Select visible incidents" checked={allVisibleSelected} onChange={toggleVisibleIncidents}/></th>
        <th>Ticket</th><th>Title &amp; Category</th><th>Priority</th><th>Status</th><th>Assigned To</th><th>SLA Countdown</th>
      </tr></thead><tbody>
        {loading ? <tr><td className="incident-table-message" colSpan={7}>Loading incidents...</td></tr>
          : loadError ? <tr><td className="incident-table-message" colSpan={7}>Incident list unavailable. Try again after checking the API.</td></tr>
          : items.length === 0 ? <tr><td className="incident-table-message" colSpan={7}>No incidents match these filters.</td></tr>
          : items.map(item => <tr key={item.id} onClick={() => navigate(`/incidents/${item.id}`)}>
            <td className="select-column" onClick={event => event.stopPropagation()}><input type="checkbox" aria-label={`Select ${item.ticketNumber}`} checked={selectedIds.includes(item.id)} onChange={() => toggleIncident(item.id)}/></td>
            <td><NavLink className="incident-ticket-link" to={`/incidents/${item.id}`} onClick={event => event.stopPropagation()}>{item.ticketNumber}</NavLink></td>
            <td><strong className="incident-title-cell">{item.title}</strong><small>{item.category} · Reported {new Date(item.createdAtUtc).toLocaleDateString(undefined, { timeZone: getUserTimezone() })}</small></td>
            <td><span className={`priority-pill priority-pill-${item.priority}`}>{priorityLabel(item.priority)}</span></td>
            <td><span className={`incident-status-pill status-${item.status}`}>{statusLabel(item.status)}</span></td>
            <td><strong className="assignee-name">{item.assignedToDisplayName || 'Unassigned'}</strong><small>{item.teamName || 'No team assigned'}</small></td>
            <td className={item.slaBreached || (item.resolutionRemainingMinutes !== null && item.resolutionRemainingMinutes <= 0 && !item.resolvedAtUtc) ? 'sla-overdue' : 'sla-remaining'}>
              {item.slaBreached ? `BREACHED (${formatRemaining(item.resolutionRemainingMinutes)})` : item.resolvedAtUtc ? 'Met' : `${formatRemaining(item.resolutionRemainingMinutes)} left`}
            </td>
          </tr>)}
      </tbody></table></div>
      <div className="incident-pagination">
        <span>Showing {firstItem} to {lastItem} of {total.toLocaleString()} {status === 'active' ? 'active ' : ''}incidents</span>
        <div><button aria-label="Previous page" disabled={page <= 1 || loading} onClick={() => setPage(current => current - 1)}><ChevronLeft size={14}/>Previous</button>
          {Array.from({ length: Math.min(totalPages, 3) }, (_, index) => {
            const pageNumber = pageWindowStart + index
            return <button key={pageNumber} aria-label={`Page ${pageNumber}`} aria-current={pageNumber === page ? 'page' : undefined} className={pageNumber === page ? 'current-page' : ''} disabled={loading} onClick={() => setPage(pageNumber)}>{pageNumber}</button>
          })}
          <button aria-label="Next page" disabled={page >= totalPages || loading} onClick={() => setPage(current => current + 1)}>Next<ChevronRight size={14}/></button>
        </div>
      </div>
    </div>
  </>
}

function CreateIncident({ user }: { user: User }) {
  const navigate = useNavigate()
  const [form, setForm] = useState({ title: '', description: '', category: 'Application', priority: 3, teamId: '' })
  const [categories, setCategories] = useState<{ categoryId: string; categoryName: string }[]>([])
  const [teams, setTeams] = useState<{ id: string; name: string }[]>([])
  const [slaPolicies, setSlaPolicies] = useState<{ priority: number; responseMinutes: number; resolutionMinutes: number; isActive: boolean }[]>([])
  const [teamsError, setTeamsError] = useState('')
  const [categoriesError, setCategoriesError] = useState('')
  const [slaError, setSlaError] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const isRequester = hasAnyRole(user, ['Requester']) && !hasAnyRole(user, operationalRoles)

  useEffect(() => {
    let active = true
    api.get('/api/categories')
      .then(({ data }) => { if (active) setCategories(data) })
      .catch(() => { if (active) setCategoriesError('Unable to load incident categories.') })
    if (!isRequester) api.get('/api/teams')
      .then(({ data }) => { if (active) setTeams(data) })
      .catch(() => { if (active) setTeamsError('Unable to load teams. You can still submit without assigning a team.') })
    if (!isRequester) api.get('/api/sla/policies')
      .then(({ data }) => { if (active) setSlaPolicies(data) })
      .catch(() => { if (active) setSlaError('Unable to load SLA policy details.') })
    return () => { active = false }
  }, [isRequester])

  const selectedPolicy = slaPolicies.find(policy => policy.priority === Number(form.priority) && policy.isActive)
  const formatSlaDuration = (minutes: number) => minutes % 60 === 0
    ? `${minutes / 60} ${minutes === 60 ? 'hour' : 'hours'}`
    : `${minutes} minutes`

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSubmitting(true)
    setError('')
    try {
      const { data } = await api.post('/api/incidents', { ...form, priority: Number(form.priority), teamId: form.teamId || null })
      navigate('/incidents', { state: { createdTicketNumber: data.ticketNumber } })
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof message === 'string' ? message : 'Incident could not be created. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }
  return <section className="create-incident-page">
    <div className="create-incident-heading">
      <button type="button" className="create-back-button" onClick={() => navigate('/incidents')}><ArrowLeft size={15}/>Back to Incidents</button>
      <div><h1>Report New Incident</h1><p>Ticket number and SLA response/resolution clocks are generated automatically on submission</p></div>
    </div>
    <div className="create-incident-layout">
      <form className="create-incident-form" onSubmit={submit}>
        {error && <div className="error" role="alert">{error}</div>}
        {categoriesError && <div className="create-load-error" role="status">{categoriesError}</div>}
        {teamsError && <div className="create-load-error" role="status">{teamsError}</div>}
        <label className="create-title-field">Incident title
          <input required value={form.title} placeholder="e.g. Production database connection failure on EU-West" onChange={e => setForm({ ...form, title: e.target.value })}/>
        </label>
        <div className="create-form-grid">
          <label>Issue category
            <select required value={form.category} disabled={categories.length === 0} onChange={e => setForm({ ...form, category: e.target.value })}>
              {categories.map(category => <option key={category.categoryId} value={category.categoryName}>{category.categoryName}</option>)}
            </select>
          </label>
          {!isRequester && <label>Priority &amp; SLA tier
            <select value={form.priority} onChange={e => setForm({ ...form, priority: Number(e.target.value) })}>
              <option value={1}>P1 - Critical</option><option value={2}>P2 - High</option><option value={3}>P3 - Medium</option><option value={4}>P4 - Low</option><option value={5}>P5 - Planning</option>
            </select>
          </label>}
        </div>
        {!isRequester && <label>Route to team (optional)
          <select value={form.teamId} onChange={e => setForm({ ...form, teamId: e.target.value })}>
            <option value="">Auto-assign via category</option>
            {teams.map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
          </select>
        </label>}
        <label className="create-description-field">Detailed description &amp; reproduction steps
          <textarea required value={form.description} placeholder="Describe error messages, affected URLs, timestamps in UTC, and impact..." onChange={e => setForm({ ...form, description: e.target.value })}/>
        </label>
        <div className="create-form-actions">
          <button type="button" onClick={() => navigate('/incidents')}>Cancel</button>
          <button className="primary" type="submit" disabled={submitting}>{submitting ? 'Submitting...' : 'Submit Incident'}</button>
        </div>
      </form>
      <aside className="create-sla-preview">
        <h2><Clock3 size={17}/>SLA Policy Preview</h2>
        <p>Based on {priorityLabel(Number(form.priority))} selection (24×7 operational calendar):</p>
        {isRequester ? <p>SLA targets will be shown on the incident after it is submitted.</p> : selectedPolicy ? <dl>
          <div><dt>Response Target</dt><dd>{formatSlaDuration(selectedPolicy.responseMinutes)}</dd></div>
          <div><dt>Resolution Target</dt><dd>{formatSlaDuration(selectedPolicy.resolutionMinutes)}</dd></div>
          <div><dt>Calendar</dt><dd>24×7 UTC</dd></div>
        </dl> : <p className="create-sla-unavailable">{slaError || 'SLA policy details are unavailable for this priority.'}</p>}
      </aside>
    </div>
  </section>
}

function IncidentDetails({ user }: { user: User }) {
  const { id } = useParams()
  const navigate = useNavigate()
  const [item, setItem] = useState<IncidentDetailsRecord | null>(null)
  const [slaDetails, setSlaDetails] = useState<IncidentSlaDetails>(null)
  const [teams, setTeams] = useState<{ id: string; name: string }[]>([])
  const [users, setUsers] = useState<{ id: string; displayName: string; teamId: string | null; isActive: boolean }[]>([])
  const [assignedTeamId, setAssignedTeamId] = useState('')
  const [assignedUserId, setAssignedUserId] = useState('')
  const [teamMemberIds, setTeamMemberIds] = useState<string[]>([])
  const [comment, setComment] = useState('')
  const [activeCommentTab, setActiveCommentTab] = useState<'public' | 'internal'>('public')
  const [loading, setLoading] = useState(true)
  const [commentSubmitting, setCommentSubmitting] = useState(false)
  const [savingAction, setSavingAction] = useState('')
  const [loadError, setLoadError] = useState('')
  const [slaError, setSlaError] = useState('')
  const [referenceError, setReferenceError] = useState('')
  const [actionError, setActionError] = useState('')
  const [actionSuccess, setActionSuccess] = useState('')
  const [clockNow, setClockNow] = useState(() => Date.now())
  const [teamMembersError, setTeamMembersError] = useState('')
  const [resolutionSummaryDraft, setResolutionSummaryDraft] = useState('')
  const [showResolutionForm, setShowResolutionForm] = useState(false)
  const [technicalDraft, setTechnicalDraft] = useState({ application: '', errorMessage: '', rootCause: '', troubleshootingSteps: '' })

  const roles = user.roles ?? []
  const canManageAssignments = roles.includes('Admin') || roles.includes('Administrator') || roles.includes('IncidentManager')
  const canChangeStatus = canManageAssignments || roles.includes('SupportEngineer')
  const canResolve = canChangeStatus
  const canAddInternalNotes = canChangeStatus

  const refresh = useCallback(async () => {
    if (!id) return
    setLoading(true)
    setLoadError('')
    try {
      const { data } = await api.get<IncidentDetailsRecord>(`/api/incidents/${id}`)
      setItem(data)
      setAssignedTeamId(data.teamId ?? '')
      setAssignedUserId(data.assignedToUserId ?? '')
      setSlaError('')
      try {
        const slaResponse = await api.get<IncidentSlaDetails>(`/api/incidents/${id}/sla`)
        setSlaDetails(slaResponse.data)
      } catch {
        setSlaDetails(null)
        setSlaError('Detailed SLA timing could not be loaded.')
      }
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setLoadError(typeof message === 'string' ? message : 'Unable to load this incident.')
    } finally {
      setLoading(false)
    }
  }, [id])

  useEffect(() => { void refresh() }, [refresh])
  useEffect(() => {
    const timer = window.setInterval(() => setClockNow(Date.now()), 60000)
    return () => window.clearInterval(timer)
  }, [])
  useEffect(() => {
    let active = true
    api.get('/api/teams')
      .then(({ data }) => { if (active) setTeams(data) })
      .catch(() => { if (active) setReferenceError('Unable to load team options.') })
    if (canManageAssignments) {
      api.get('/api/users')
        .then(({ data }) => { if (active) setUsers(data) })
        .catch(() => { if (active) setReferenceError('Unable to load assignment options.') })
    }
    return () => { active = false }
  }, [canManageAssignments])
  useEffect(() => {
    let active = true
    setTeamMemberIds([])
    setTeamMembersError('')
    if (!assignedTeamId || !canManageAssignments) return () => { active = false }
    api.get<{ id: string; isActive: boolean }[]>(`/api/teams/${assignedTeamId}/members`)
      .then(({ data }) => { if (active) setTeamMemberIds(data.filter(member => member.isActive).map(member => member.id)) })
      .catch(() => { if (active) setTeamMembersError('Unable to load support team members.') })
    return () => { active = false }
  }, [assignedTeamId, canManageAssignments])

  const requestErrorMessage = (requestError: unknown, fallback: string) => {
    const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
    return typeof message === 'string' ? message : fallback
  }
  const performAction = async (action: string, operation: () => Promise<unknown>, successMessage: string) => {
    setSavingAction(action)
    setActionError('')
    setActionSuccess('')
    try {
      await operation()
      await refresh()
      setActionSuccess(successMessage)
    } catch (requestError) {
      setActionError(requestErrorMessage(requestError, 'The incident update could not be saved.'))
    } finally {
      setSavingAction('')
    }
  }
  const updateStatus = (status: number) => {
    if (!id) return
    if (status === 4) {
      setShowResolutionForm(true)
      return
    }
    void performAction('status', () => api.patch(`/api/incidents/${id}/status`, { status }),
      `Status updated to ${statusLabel(status)}.`)
  }
  const saveAssignment = () => {
    if (!id) return
    void performAction('assignment', () => api.patch(`/api/incidents/${id}/assign`, {
      engineerUserId: assignedUserId || null,
      teamId: assignedTeamId || null,
    }), 'Assignment updated.')
  }
  const escalate = () => {
    if (!id) return
    void performAction('priority', () => api.patch(`/api/incidents/${id}/priority`, 1), 'Priority escalated to P1 · Critical.')
  }
  const resolveIncident = () => {
    setShowResolutionForm(true)
  }
  const submitResolution = async (event: FormEvent) => {
    event.preventDefault()
    const summary = resolutionSummaryDraft.trim()
    if (!id || summary.length < 3) return
    setSavingAction('resolve')
    setActionError('')
    setActionSuccess('')
    try {
      await api.post(`/api/incidents/${id}/resolve`, { resolutionSummary: summary, ...technicalDraft })
      setResolutionSummaryDraft('')
      setTechnicalDraft({ application: '', errorMessage: '', rootCause: '', troubleshootingSteps: '' })
      setShowResolutionForm(false)
      await refresh()
      setActionSuccess('Incident resolved.')
    } catch (requestError) {
      setActionError(requestErrorMessage(requestError, 'The incident could not be resolved.'))
    } finally {
      setSavingAction('')
    }
  }
  const reopenIncident = () => {
    if (!id) return
    void performAction('reopen', () => api.post(`/api/incidents/${id}/reopen`), 'Incident reopened.')
  }
  const addComment = async (event: FormEvent) => {
    event.preventDefault()
    if (!id || !comment.trim()) return
    setCommentSubmitting(true)
    setActionError('')
    setActionSuccess('')
    try {
      await api.post(`/api/incidents/${id}/comments`, { body: comment.trim(), isInternal: activeCommentTab === 'internal' })
      setComment('')
      await refresh()
      setActionSuccess(activeCommentTab === 'internal' ? 'Internal work note added.' : 'Public comment posted.')
    } catch (requestError) {
      setActionError(requestErrorMessage(requestError, 'The comment could not be posted.'))
    } finally {
      setCommentSubmitting(false)
    }
  }

  if (loading && !item) return <div className="empty">Loading incident...</div>
  if (!item) return <div className="incident-detail-message"><p role="alert">{loadError || 'Incident not found.'}</p><button type="button" onClick={() => navigate('/incidents')}>Back to incidents</button></div>

  const comments = item.comments ?? []
  const publicComments = comments.filter(entry => !entry.isInternal)
  const internalComments = comments.filter(entry => entry.isInternal)
  const visibleComments = (activeCommentTab === 'public' ? publicComments : internalComments)
    .slice().sort((first, second) => Date.parse(first.createdAtUtc) - Date.parse(second.createdAtUtc))
  const history = (item.history ?? []).slice().sort((first, second) => Date.parse(second.createdAtUtc) - Date.parse(first.createdAtUtc))
  const usersById = new Map(users.map(entry => [entry.id, entry.displayName]))
  const displayName = (userId: string) => usersById.get(userId) ?? (userId === user.id ? user.displayName : userId.slice(0, 8))
  const teamUsers = users.filter(entry => entry.isActive && Boolean(assignedTeamId) &&
    (entry.teamId === assignedTeamId || teamMemberIds.includes(entry.id)))
  const allowedNextStatuses: Record<number, number[]> = {
    0: [1],
    1: [2, 3],
    2: [3, 4],
    3: [2],
    4: [5],
    5: [],
  }
  const statusOptions = [item.status, ...(allowedNextStatuses[item.status] ?? [])]
  const responseDeadline = slaDetails?.responseDeadlineUtc ?? item.sla?.responseDeadlineUtc
  const resolutionDeadline = slaDetails?.resolutionDeadlineUtc ?? item.sla?.resolutionDeadlineUtc
  const responseMet = Boolean(slaDetails?.respondedAtUtc)
  const resolutionMet = Boolean(slaDetails?.resolvedAtUtc || item.resolvedAtUtc)
  const responseBreached = slaDetails?.responseBreached ?? item.sla?.responseBreached ?? false
  const resolutionBreached = slaDetails?.resolutionBreached ?? item.sla?.resolutionBreached ?? false
  const responseOverdue = !responseMet && (responseBreached || Boolean(responseDeadline && Date.parse(responseDeadline) < clockNow))
  const resolutionOverdue = !resolutionMet && (resolutionBreached || Boolean(resolutionDeadline && Date.parse(resolutionDeadline) < clockNow))
  const responseSlaClass = responseBreached || responseOverdue ? 'breached' : responseMet ? 'met' : 'on-track'
  const resolutionSlaClass = resolutionBreached || resolutionOverdue ? 'breached' : resolutionMet ? 'met' : 'on-track'

  return <section className="incident-detail-page">
    <div className="incident-detail-heading">
      <button type="button" className="incident-back-button" onClick={() => navigate('/incidents')}><ArrowLeft size={14}/>Incidents</button>
      <div className="incident-detail-title">
        <div className="incident-detail-meta"><span>{item.ticketNumber}</span><span className={`priority-pill priority-pill-${item.priority}`}>{priorityLabel(item.priority)}</span><span className={`incident-status-pill status-${item.status}`}>{statusLabel(item.status)}</span>{item.isDemoData && <DemoBadge/>}</div>
        <h1>{item.title}</h1>
      </div>
      <div className="incident-detail-actions">
        {canManageAssignments && item.priority !== 1 && <button type="button" className="incident-escalate-button" disabled={Boolean(savingAction)} onClick={escalate}>{savingAction === 'priority' ? 'Escalating…' : 'Escalate Incident'}</button>}
        {canResolve && item.status === 4 && <button type="button" className="primary" disabled={Boolean(savingAction)} onClick={reopenIncident}>{savingAction === 'reopen' ? 'Reopening…' : 'Reopen Incident'}</button>}
        {canResolve && item.status !== 4 && item.status !== 5 && <button type="button" className="primary" disabled={Boolean(savingAction)} onClick={resolveIncident}>{savingAction === 'resolve' ? 'Resolving…' : 'Resolve Incident'}</button>}
      </div>
    </div>
    {loadError && <div className="incident-detail-error" role="alert">{loadError}</div>}
    {actionError && <div className="incident-detail-error" role="alert">{actionError}</div>}
    {actionSuccess && <div className="incident-detail-success" role="status">{actionSuccess}</div>}
    {showResolutionForm && <form className="incident-detail-card incident-resolution-form" onSubmit={submitResolution}>
      <h2>Resolution Summary</h2>
      <p>Describe the fix and verification. This summary will be visible to the requester.</p>
      <textarea aria-label="Resolution summary" value={resolutionSummaryDraft} onChange={event => setResolutionSummaryDraft(event.target.value)} minLength={3} maxLength={8000} required/>
      <p>Optional details for staff. They help to find this incident when a similar one is reported.</p>
      <label>Application<input value={technicalDraft.application} maxLength={120} onChange={event => setTechnicalDraft(current => ({ ...current, application: event.target.value }))}/></label>
      <label>Error message<textarea value={technicalDraft.errorMessage} maxLength={4000} onChange={event => setTechnicalDraft(current => ({ ...current, errorMessage: event.target.value }))}/></label>
      <label>Root cause<textarea value={technicalDraft.rootCause} maxLength={4000} onChange={event => setTechnicalDraft(current => ({ ...current, rootCause: event.target.value }))}/></label>
      <label>Troubleshooting steps<textarea value={technicalDraft.troubleshootingSteps} maxLength={8000} onChange={event => setTechnicalDraft(current => ({ ...current, troubleshootingSteps: event.target.value }))}/></label>
      <button type="button" className="incident-save-assignment" disabled={Boolean(savingAction)} onClick={() => { setShowResolutionForm(false); setResolutionSummaryDraft('') }}>Cancel</button>
      <button type="submit" className="primary" disabled={Boolean(savingAction) || resolutionSummaryDraft.trim().length < 3}>{savingAction === 'resolve' ? 'Resolving…' : 'Confirm Resolution'}</button>
    </form>}
    <div className="incident-detail-layout">
      <div className="incident-detail-main">
        <section className="incident-detail-card incident-description-card">
          <div className="incident-card-heading"><h2>Incident Description</h2><time>{formatDetailDate(item.createdAtUtc)}</time></div>
          <p>{item.description}</p>
        </section>
        {item.status === 4 && item.resolutionSummary && <section className="incident-detail-card incident-description-card">
          <h2>Resolution Summary</h2><p>{item.resolutionSummary}</p>
        </section>}
        {(item.application || item.errorMessage || item.rootCause || item.troubleshootingSteps) && <section className="incident-detail-card incident-technical">
          <h2>Technical Details</h2>
          <dl>{([['Application', item.application], ['Error message', item.errorMessage], ['Root cause', item.rootCause], ['Troubleshooting steps', item.troubleshootingSteps]] as const)
            .filter(([, value]) => value).map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
        </section>}
        {canChangeStatus && <Investigation key={`ai-${item.id}`} incidentId={item.id}/>}
        {canChangeStatus && <SimilarIncidents key={item.id} incidentId={item.id}/>}
        <section className="incident-detail-card incident-comments-card">
          <div className="incident-comment-tabs" role="tablist" aria-label="Incident comments">
            <button type="button" role="tab" aria-selected={activeCommentTab === 'public'} className={activeCommentTab === 'public' ? 'active' : ''} onClick={() => setActiveCommentTab('public')}>Public Comments ({publicComments.length})</button>
            {canAddInternalNotes && <button type="button" role="tab" aria-selected={activeCommentTab === 'internal'} className={activeCommentTab === 'internal' ? 'active' : ''} onClick={() => setActiveCommentTab('internal')}>Internal Work Notes ({internalComments.length})</button>}
          </div>
          <div className="incident-comment-list">
            {visibleComments.length ? visibleComments.map(entry => <article className={`incident-detail-comment${entry.isInternal ? ' internal' : ''}`} key={entry.id}>
              <div><strong>{displayName(entry.authorUserId)}</strong><time>{formatDetailTime(entry.createdAtUtc)}</time></div>
              <p>{entry.body}</p>
            </article>) : <p className="incident-detail-empty">{activeCommentTab === 'public' ? 'No public comments yet.' : 'No internal work notes yet.'}</p>}
          </div>
          <form className="incident-comment-composer" onSubmit={addComment}>
            <textarea aria-label={activeCommentTab === 'internal' ? 'Add an internal work note' : 'Add a public comment'} value={comment} onChange={event => setComment(event.target.value)} placeholder={activeCommentTab === 'internal' ? 'Add an internal work note...' : 'Add a public comment...'} required/>
            <button type="submit" className="primary" disabled={commentSubmitting || !comment.trim()}>{commentSubmitting ? 'Posting…' : activeCommentTab === 'internal' ? 'Add Work Note' : 'Post Comment'}</button>
          </form>
        </section>
        <section className="incident-detail-card incident-history-card">
          <h2>Audit History</h2>
          {history.length ? <ul>{history.map(entry => <li key={entry.id}>
            <span>{entry.action}{entry.details ? `: ${entry.details}` : ''} <small>by {displayName(entry.actorUserId)}</small></span>
            <time>{formatDetailTime(entry.createdAtUtc)}</time>
          </li>)}</ul> : <p className="incident-detail-empty">No audit history available.</p>}
        </section>
      </div>
      <aside className="incident-detail-sidebar">
        <section className="incident-detail-card incident-sla-card">
          <div className="incident-card-heading"><h2>SLA Tracking</h2><span>24×7 UTC</span></div>
          <div className={`incident-sla-metric ${responseSlaClass}`}>
            <div><strong>Response SLA</strong><b>{responseSlaClass === 'met' ? 'MET' : responseSlaClass === 'breached' ? 'BREACHED' : 'ON TRACK'}</b></div>
            <small>{responseMet && slaDetails?.respondedAtUtc ? `Responded ${formatDetailDate(slaDetails.respondedAtUtc)}` : formatDetailCountdown(responseDeadline, clockNow)}</small>
          </div>
          <div className={`incident-sla-metric ${resolutionSlaClass}`}>
            <div><strong>Resolution SLA</strong><b>{resolutionSlaClass === 'met' ? 'MET' : resolutionSlaClass === 'breached' ? 'BREACHED' : 'ON TRACK'}</b></div>
            <small>{resolutionMet && (slaDetails?.resolvedAtUtc || item.resolvedAtUtc) ? `Resolved ${formatDetailDate((slaDetails?.resolvedAtUtc || item.resolvedAtUtc)! )}` : formatDetailCountdown(resolutionDeadline, clockNow)}</small>
          </div>
          {slaError && <p className="incident-detail-muted" role="status">{slaError}</p>}
        </section>
        <section className="incident-detail-card incident-properties-card">
          <h2>Properties</h2>
          <label>Status
            <select aria-label="Incident status" value={item.status} disabled={!canChangeStatus || Boolean(savingAction)} onChange={event => updateStatus(Number(event.target.value))}>
              {statusOptions.map(status => <option key={status} value={status}>{statusLabel(status)}</option>)}
            </select>
          </label>
          <label>Assigned Team
            <select aria-label="Assigned team" value={assignedTeamId} disabled={!canManageAssignments || Boolean(savingAction)} onChange={event => { setAssignedTeamId(event.target.value); setAssignedUserId('') }}>
              <option value="">Unassigned</option>{teams.map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
            </select>
          </label>
          <label>Assigned Engineer
            <select aria-label="Assigned engineer" value={assignedUserId} disabled={!canManageAssignments || Boolean(savingAction)} onChange={event => setAssignedUserId(event.target.value)}>
              <option value="">Unassigned</option>{teamUsers.map(engineer => <option key={engineer.id} value={engineer.id}>{engineer.displayName}</option>)}
              {assignedUserId && !teamUsers.some(engineer => engineer.id === assignedUserId) && <option value={assignedUserId}>{displayName(assignedUserId)}</option>}
            </select>
          </label>
          {canManageAssignments && <button type="button" className="incident-save-assignment" disabled={Boolean(savingAction) || (assignedTeamId === (item.teamId ?? '') && assignedUserId === (item.assignedToUserId ?? ''))} onClick={saveAssignment}>{savingAction === 'assignment' ? 'Saving…' : 'Save Assignment'}</button>}
          {(referenceError || teamMembersError) && <p className="incident-detail-muted" role="status">{referenceError || teamMembersError}</p>}
          <dl className="incident-property-list">
            <div><dt>Requester</dt><dd>{displayName(item.createdByUserId)}</dd></div>
            <div><dt>Category</dt><dd>{item.category}</dd></div>
            <div><dt>Priority</dt><dd>{priorityLabel(item.priority)}</dd></div>
          </dl>
        </section>
      </aside>
    </div>
  </section>
}

function formatSlaClock(deadline: string, completedAt: string | null, completedMinutes: number | null, breached: boolean, now: number) {
  const deadlineTime = Date.parse(deadline)
  if (Number.isNaN(deadlineTime)) return 'Unavailable'
  if (completedAt && !breached) {
    if (completedMinutes === null) return 'MET'
    const minutes = Math.max(0, Math.round(completedMinutes))
    return `MET (${String(Math.floor(minutes / 60)).padStart(2, '0')}h ${String(minutes % 60).padStart(2, '0')}m)`
  }
  const difference = deadlineTime - now
  const totalMinutes = Math.ceil(Math.abs(difference) / 60000)
  const hours = String(Math.floor(totalMinutes / 60)).padStart(2, '0')
  const minutes = String(totalMinutes % 60).padStart(2, '0')
  if (breached || difference < 0) return `BREACHED (-${hours}h ${minutes}m)`
  return `${hours}h ${minutes}m left`
}

type SlaPolicyRecord = {
  id: string
  name: string
  priority: number
  responseMinutes: number
  resolutionMinutes: number
  isActive: boolean
}

function formatPolicyDuration(minutes: number) {
  if (minutes % 60 === 0) {
    const hours = minutes / 60
    return `${hours} ${hours === 1 ? 'hour' : 'hours'}`
  }
  return `${minutes} ${minutes === 1 ? 'minute' : 'minutes'}`
}

function SlaPolicies({ user }: { user: User }) {
  const [policies, setPolicies] = useState<SlaPolicyRecord[]>([])
  const [originalPolicies, setOriginalPolicies] = useState<SlaPolicyRecord[]>([])
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [success, setSuccess] = useState('')
  const canEdit = user.roles?.some(role => role === 'Admin' || role === 'Administrator') ?? false

  const loadPolicies = useCallback(async (showLoading = false) => {
    if (showLoading) setLoading(true)
    try {
      const { data } = await api.get<SlaPolicyRecord[]>('/api/sla/policies')
      setError('')
      const sorted = data.slice().sort((first, second) => first.priority - second.priority)
      setPolicies(sorted)
      setOriginalPolicies(sorted)
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof message === 'string' ? message : 'Unable to load SLA policies.')
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => { void loadPolicies() }, [loadPolicies])

  const hasChanges = policies.some(policy => {
    const original = originalPolicies.find(entry => entry.id === policy.id)
    return !original || policy.responseMinutes !== original.responseMinutes ||
      policy.resolutionMinutes !== original.resolutionMinutes || policy.isActive !== original.isActive
  })

  const updatePolicy = (id: string, update: Partial<SlaPolicyRecord>) => {
    setPolicies(current => current.map(policy => policy.id === id ? { ...policy, ...update } : policy))
    setError('')
    setSuccess('')
  }

  const savePolicies = async (event: FormEvent) => {
    event.preventDefault()
    if (!canEdit || !hasChanges) return
    if (policies.some(policy => !Number.isInteger(policy.responseMinutes) || policy.responseMinutes < 1 ||
      !Number.isInteger(policy.resolutionMinutes) || policy.resolutionMinutes < 1)) {
      setError('Response and resolution targets must be whole numbers greater than zero.')
      return
    }

    setSaving(true)
    setError('')
    setSuccess('')
    try {
      await Promise.all(policies.map(policy => api.put(`/api/sla/policies/${policy.id}`, {
        name: policy.name,
        priority: policy.priority,
        responseMinutes: policy.responseMinutes,
        resolutionMinutes: policy.resolutionMinutes,
        isActive: policy.isActive,
      })))
      setOriginalPolicies(policies)
      setSuccess('SLA policy changes saved.')
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof message === 'string'
        ? message
        : 'Unable to save every policy. Reload to verify which changes were applied.')
    } finally {
      setSaving(false)
    }
  }

  return <section className="sla-policy-page">
    <div className="sla-policy-heading">
      <div>
        <h1>SLA Policy Management</h1>
        <p>Configure response targets, resolution deadlines, and policy availability by priority</p>
      </div>
      <NavLink to="/sla" className="sla-policy-monitor-link"><Activity size={14}/>SLA Monitor</NavLink>
    </div>
    <form className="sla-policy-card" onSubmit={savePolicies}>
      <div className="sla-policy-card-heading">
        <div>
          <h2>Priority SLA Matrix (24×7 Calendar)</h2>
          <p>Policy thresholds are applied when an incident is created.</p>
        </div>
        {canEdit && <button className="primary" type="submit" disabled={saving || loading || !hasChanges}>
          {saving ? 'Saving Changes…' : 'Save Policy Changes'}
        </button>}
      </div>
      {error && <div className="sla-policy-message error" role="alert">{error}<button type="button" onClick={() => void loadPolicies(true)}>Reload policies</button></div>}
      {success && <div className="sla-policy-message success-message" role="status">{success}</div>}
      {!canEdit && <p className="sla-policy-readonly">You can view policies, but only administrators can change them.</p>}
      <div className="sla-policy-table-wrap">
        <table className="sla-policy-table">
          <thead><tr><th>Priority</th><th>Response SLA</th><th>Resolution SLA</th><th>Policy Status</th></tr></thead>
          <tbody>
            {loading ? <tr><td className="sla-policy-empty" colSpan={4}>Loading SLA policies…</td></tr>
              : policies.length ? policies.map(policy => <tr key={policy.id}>
                <td><span className={`priority-pill priority-pill-${policy.priority}`}>{priorityLabel(policy.priority)}</span></td>
                <td>
                  {canEdit ? <label className="sla-policy-duration"><input aria-label={`${priorityLabel(policy.priority)} response target in minutes`} type="number" min="1" step="1" required value={policy.responseMinutes} onChange={event => updatePolicy(policy.id, { responseMinutes: Number(event.target.value) })}/><span>minutes</span></label>
                    : <strong className="sla-policy-readonly-value">{formatPolicyDuration(policy.responseMinutes)}</strong>}
                </td>
                <td>
                  {canEdit ? <label className="sla-policy-duration"><input aria-label={`${priorityLabel(policy.priority)} resolution target in minutes`} type="number" min="1" step="1" required value={policy.resolutionMinutes} onChange={event => updatePolicy(policy.id, { resolutionMinutes: Number(event.target.value) })}/><span>minutes</span></label>
                    : <strong className="sla-policy-readonly-value">{formatPolicyDuration(policy.resolutionMinutes)}</strong>}
                </td>
                <td>{canEdit
                  ? <select aria-label={`${priorityLabel(policy.priority)} policy status`} value={policy.isActive ? 'active' : 'inactive'} onChange={event => updatePolicy(policy.id, { isActive: event.target.value === 'active' })}><option value="active">Active</option><option value="inactive">Inactive</option></select>
                  : <span className={`sla-policy-state ${policy.isActive ? 'active' : 'inactive'}`}>{policy.isActive ? 'Active' : 'Inactive'}</span>}</td>
              </tr>) : <tr><td className="sla-policy-empty" colSpan={4}>{error ? 'Policies could not be loaded.' : 'No SLA policies found.'}</td></tr>}
          </tbody>
        </table>
      </div>
      <p className="sla-policy-footnote">All SLA clocks use a continuous 24×7 UTC calendar.</p>
    </form>
  </section>
}

function SlaMonitor() {
  const navigate = useNavigate()
  const [data, setData] = useState<SlaMonitorData | null>(null)
  const [loading, setLoading] = useState(true)
  const [refreshing, setRefreshing] = useState(false)
  const [error, setError] = useState('')
  const [now, setNow] = useState(() => Date.now())

  const refresh = useCallback(async (background = false) => {
    if (background) setRefreshing(true)
    else setLoading(true)
    setError('')
    try {
      const response = await api.get<SlaMonitorData>('/api/sla/monitor')
      setData(response.data)
      setNow(Date.now())
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof message === 'string' ? message : 'Unable to load SLA monitor data.')
    } finally {
      setLoading(false)
      setRefreshing(false)
    }
  }, [])

  useEffect(() => {
    void refresh()
    const refreshTimer = window.setInterval(() => { void refresh(true) }, 60000)
    const clockTimer = window.setInterval(() => setNow(Date.now()), 15000)
    return () => {
      window.clearInterval(refreshTimer)
      window.clearInterval(clockTimer)
    }
  }, [refresh])

  const metrics = data?.metrics
  return <section className="sla-monitor-page">
    <div className="sla-monitor-heading">
      <div>
        <h1>SLA Monitor &amp; Breach Watch</h1>
        <p>Independent response &amp; resolution clocks · Monitor refreshes every 60 seconds</p>
      </div>
      <div className="sla-monitor-actions">
        <span className="sla-monitor-live"><i/>Live monitoring</span>
        <button type="button" className="sla-refresh-button" onClick={() => void refresh(true)} disabled={refreshing}>
          <RefreshCw size={13} className={refreshing ? 'sla-refresh-spinning' : ''}/>{refreshing ? 'Refreshing…' : 'Refresh'}
        </button>
      </div>
    </div>
    {error && <div className="sla-monitor-error" role="alert">{error}<button type="button" onClick={() => void refresh()}>Retry</button></div>}
    <div className="sla-monitor-kpis">
      <article className="sla-monitor-kpi response">
        <span>Response SLA Met</span>
        <div><strong>{metrics?.responseSlaMet == null ? '—' : `${metrics.responseSlaMet}%`}</strong><small>{metrics ? `${metrics.responseEvaluated} evaluated` : 'Loading'}</small></div>
      </article>
      <article className="sla-monitor-kpi resolution">
        <span>Resolution SLA Met</span>
        <div><strong>{metrics?.resolutionSlaMet == null ? '—' : `${metrics.resolutionSlaMet}%`}</strong><small>{metrics ? `${metrics.resolutionEvaluated} evaluated` : 'Loading'}</small></div>
      </article>
      <article className="sla-monitor-kpi at-risk">
        <span>At Risk (&lt;30m left)</span>
        <div><strong>{metrics?.atRisk ?? '—'}</strong><small>Active SLAs due soon</small></div>
      </article>
      <article className="sla-monitor-kpi active-breaches">
        <span>Active Breaches</span>
        <div><strong>{metrics?.activeBreaches ?? '—'}</strong><small>{metrics ? `${metrics.responseBreaches} response · ${metrics.resolutionBreaches} resolution` : 'Loading'}</small></div>
      </article>
    </div>
    <section className="sla-monitor-table-card">
      <div className="sla-monitor-table-heading">
        <div><h2>Active SLA Countdowns &amp; Breaches</h2><p>Response and resolution deadlines sorted by urgency</p></div>
        <NavLink to="/sla/policies">Configure policies</NavLink>
      </div>
      <div className="sla-monitor-table-wrap">
        <table className="sla-monitor-table">
          <thead><tr><th>Ticket</th><th>Priority</th><th>Response Clock</th><th>Resolution Clock</th><th>Escalation Tier</th></tr></thead>
          <tbody>
            {loading && !data ? <tr><td colSpan={5} className="sla-monitor-empty">Loading SLA data…</td></tr>
              : data?.incidents.length ? data.incidents.map(incident => {
                const responseClock = formatSlaClock(incident.responseDeadlineUtc, incident.respondedAtUtc, incident.responseMinutes, incident.responseBreached, now)
                const resolutionClock = formatSlaClock(incident.resolutionDeadlineUtc, incident.resolvedAtUtc, null, incident.resolutionBreached, now)
                return <tr className="sla-monitor-row" key={incident.incidentId} onClick={() => navigate(`/incidents/${incident.incidentId}`)}>
                  <td><NavLink to={`/incidents/${incident.incidentId}`} onClick={event => event.stopPropagation()}>{incident.ticketNumber}</NavLink></td>
                  <td><span className={`priority-pill priority-pill-${incident.priority}`}>{priorityLabel(incident.priority)}</span></td>
                  <td className={incident.responseBreached || responseClock.startsWith('BREACHED') ? 'sla-monitor-clock breached' : incident.respondedAtUtc ? 'sla-monitor-clock met' : 'sla-monitor-clock'}>{responseClock}</td>
                  <td className={incident.resolutionBreached || resolutionClock.startsWith('BREACHED') ? 'sla-monitor-clock breached' : incident.resolvedAtUtc ? 'sla-monitor-clock met' : 'sla-monitor-clock'}>{resolutionClock}</td>
                  <td>{incident.escalationTier}</td>
                </tr>
              }) : <tr><td colSpan={5} className="sla-monitor-empty">{error ? 'SLA data could not be loaded.' : 'No active incidents are being tracked.'}</td></tr>}
          </tbody>
        </table>
      </div>
      <div className="sla-monitor-footer">
        <span>{data ? `${data.incidents.length} active incidents monitored` : 'Waiting for monitor data'}</span>
        {data && <span>Last updated {formatDetailTime(data.generatedAtUtc)}</span>}
      </div>
    </section>
  </section>
}

function App() {
  const [auth,setAuth]=useState<User|null>(null)
  const [expiresAtUtc,setExpiresAtUtc]=useState(localStorage.getItem('resolveit-expires-at') || '')
  const [sessionChecked,setSessionChecked]=useState(false)
  useEffect(() => {
    let active = true
    api.get('/api/auth/me').then(({ data }) => {
      if (!active) return
      setAuth(data as User)
      localStorage.setItem('resolveit-user', JSON.stringify(data))
    }).catch(() => {
      localStorage.removeItem('resolveit-user')
      localStorage.removeItem('resolveit-expires-at')
    }).finally(() => { if (active) setSessionChecked(true) })
    return () => { active = false }
  }, [])
  const login=(user:User,expires:string)=>{localStorage.setItem('resolveit-user',JSON.stringify(user));localStorage.setItem('resolveit-expires-at',expires);setExpiresAtUtc(expires);setAuth(user)}
  const updateUser=(user:User)=>{localStorage.setItem('resolveit-user',JSON.stringify(user));setAuth(user)}
  const clearSession=()=>{localStorage.removeItem('resolveit-user');localStorage.removeItem('resolveit-expires-at');setAuth(null);setExpiresAtUtc('')}
  const logout=()=>{void api.post('/api/auth/logout').catch(()=>undefined).finally(clearSession)}
  if (!sessionChecked) return <div className="login-page"><p>Checking your session…</p></div>
  if(!auth) return <BrowserRouter><Routes>
    <Route path="/forgot-password" element={<ForgotPassword/>}/>
    <Route path="/account/setup-password" element={<PasswordSetup mode="setup"/>}/>
    <Route path="/account/reset-password" element={<PasswordSetup mode="reset"/>}/>
    <Route path="*" element={<Login onLogin={login}/>}/>
  </Routes></BrowserRouter>
  if (auth.mustChangePassword) return <BrowserRouter><RequiredPasswordChange onLogout={logout}/></BrowserRouter>
  const requesterOnly = hasAnyRole(auth, ['Requester']) && !hasAnyRole(auth, operationalRoles) && !hasAnyRole(auth, ['SupportEngineer'])
  const engineerOnly = hasAnyRole(auth, ['SupportEngineer']) && !hasAnyRole(auth, operationalRoles) && !hasAnyRole(auth, ['Requester'])
  const managerOnly = hasAnyRole(auth, ['IncidentManager']) && !hasAnyRole(auth, ['Admin','Administrator'])
  return <BrowserRouter><Shell user={auth} onLogout={logout}><Routes>
    <Route path="/" element={requesterOnly ? <RequesterDashboard user={auth}/> : engineerOnly ? <EngineerDashboard user={auth}/> : managerOnly ? <ManagerDashboard/> : hasAnyRole(auth, ['Admin','Administrator']) ? <AdminDashboard/> : <Dashboard/>}/><Route path="/incidents" element={requesterOnly ? <RequesterIncidents/> : engineerOnly ? <EngineerAssignedIncidents user={auth}/> : <Incidents/>}/><Route path="/incidents/new" element={<RoleRoute user={auth} roles={['Admin','Administrator','IncidentManager','Requester']}>{requesterOnly ? <RequesterCreateIncident user={auth}/> : <CreateIncident user={auth}/>}</RoleRoute>}/><Route path="/incidents/:id" element={requesterOnly ? <RequesterIncidentDetail user={auth}/> : <IncidentDetails user={auth}/>}/>
    <Route path="/manager/unassigned" element={<RoleRoute user={auth} roles={operationalRoles}><ManagerUnassignedIncidents/></RoleRoute>}/>
    <Route path="/manager/assignments" element={<RoleRoute user={auth} roles={operationalRoles}><ManagerAssignmentConsole/></RoleRoute>}/>
    <Route path="/manager/escalations" element={<RoleRoute user={auth} roles={operationalRoles}><ManagerEscalations/></RoleRoute>}/>
    <Route path="/engineer/tasks" element={<RoleRoute user={auth} roles={['SupportEngineer']}><EngineerPendingTasks user={auth}/></RoleRoute>}/>
    <Route path="/engineer/notes" element={<RoleRoute user={auth} roles={['SupportEngineer']}><EngineerWorkNotes user={auth}/></RoleRoute>}/>
    <Route path="/engineer/performance" element={<RoleRoute user={auth} roles={['SupportEngineer']}><EngineerPerformance user={auth}/></RoleRoute>}/>
    <Route path="/sla" element={<RoleRoute user={auth} roles={internalRoles}><SlaMonitor/></RoleRoute>}/><Route path="/sla/policies" element={<RoleRoute user={auth} roles={internalRoles}><SlaPolicies user={auth}/></RoleRoute>}/>
    <Route path="/changes" element={<RoleRoute user={auth} roles={operationalRoles}><ChangeManagement user={auth}/></RoleRoute>}/>
    <Route path="/profile" element={requesterOnly ? <RequesterProfile user={auth} onUserUpdate={updateUser}/> : engineerOnly ? <EngineerProfile user={auth} onUserUpdate={updateUser}/> : managerOnly ? <ManagerProfile user={auth} onUserUpdate={updateUser}/> : <UserProfile user={auth} onUserUpdate={updateUser} expiresAtUtc={expiresAtUtc}/>}/>
    <Route path="/settings" element={<RoleRoute user={auth} roles={['Admin','Administrator']}><SystemSettings/></RoleRoute>}/>
    <Route path="/teams" element={<RoleRoute user={auth} roles={[...operationalRoles,'SupportEngineer']}>{engineerOnly ? <EngineerTeamIncidents user={auth}/> : managerOnly ? <ManagerTeamMonitoring/> : <TeamManagement user={auth}/>}</RoleRoute>}/>
    <Route path="/users" element={<RoleRoute user={auth} roles={operationalRoles}><UserManagement user={auth}/></RoleRoute>}/>
    <Route path="/problems" element={<RoleRoute user={auth} roles={operationalRoles}><ProblemManagement user={auth}/></RoleRoute>}/>
    <Route path="/intelligence" element={<RoleRoute user={auth} roles={internalRoles}><Intelligence/></RoleRoute>}/>
    <Route path="/assistant/:id?" element={<Assistant/>}/>
    <Route path="/knowledge" element={<KnowledgeBase user={auth}/>}/>
    <Route path="/reports" element={<RoleRoute user={auth} roles={operationalRoles}><Reports/></RoleRoute>}/>
    <Route path="/admin/roles" element={<RoleRoute user={auth} roles={['Admin','Administrator']}><AdminRoleManagement/></RoleRoute>}/>
    <Route path="/admin/create-user" element={<RoleRoute user={auth} roles={['Admin','Administrator']}><AdminCreateUserPage/></RoleRoute>}/>
    <Route path="/admin/job-categories" element={<RoleRoute user={auth} roles={['Admin','Administrator']}><AdminJobCategories/></RoleRoute>}/>
    <Route path="/admin/ai-monitoring" element={<RoleRoute user={auth} roles={['Admin','Administrator']}><AiMonitoring/></RoleRoute>}/>
    <Route path="/admin/audit" element={<RoleRoute user={auth} roles={['Admin','Administrator']}><AdminAuditHistory/></RoleRoute>}/>
    <Route path="*" element={<Navigate to="/" replace/>}/>
  </Routes></Shell></BrowserRouter>
}

export default App
