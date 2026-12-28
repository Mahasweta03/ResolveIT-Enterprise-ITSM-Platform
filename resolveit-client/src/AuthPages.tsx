import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import axios from 'axios'
import { ArrowLeft, ArrowRight, BadgeCheck, CheckCircle2, CircleAlert, Eye, EyeOff, HardHat, LoaderCircle, Lock, Mail, Server, ShieldCheck, User, UserCog, Users, Zap } from 'lucide-react'
import type { LucideIcon } from 'lucide-react'
import { api } from './api'
import { completeServerAddress, getServer, isApp, setServer, setToken } from './platform'
import './auth.css'

// Only a visual choice. The account decides which role somebody gets.
const userTypes: { name: string; icon: LucideIcon }[] = [
  { name: 'Admin', icon: UserCog }, { name: 'Manager', icon: Users }, { name: 'Engineer', icon: HardHat }, { name: 'Requester', icon: User },
]

// Invented. Nobody is signed in yet, so real incidents must not appear here.
const exampleIncidents = [
  { id: 'INC-1042', text: 'Core DB Connection Pool · Assigned to an engineer', badge: 'P1 · 08m', tone: 'critical' },
  { id: 'INC-1045', text: 'VPN Gateway Timeout · Escalated to Network Support', badge: 'P2 · 42m', tone: 'warning' },
  { id: 'INC-1048', text: 'Expired Access Token · Verified & Closed', badge: 'Resolved', tone: 'success' },
]

const serverMessage = (error: unknown, fallback: string) => {
  const message = axios.isAxiosError(error) && error.response?.data?.message
  return typeof message === 'string' ? message : fallback
}

function SystemStatus() {
  const [status, setStatus] = useState<'checking' | 'up' | 'down'>('checking')
  useEffect(() => {
    let active = true
    const check = () => api.get('/health/ready', { timeout: 8000 }).then(() => { if (active) setStatus('up') }).catch(() => { if (active) setStatus('down') })
    void check()
    const timer = window.setInterval(check, 30000)
    return () => { active = false; window.clearInterval(timer) }
  }, [])
  const text = { checking: 'CHECKING STATUS', up: 'SYSTEM ONLINE', down: 'SYSTEM UNAVAILABLE' }[status]
  return <div className="auth-status" role="status"><span className={`auth-status-dot is-${status}`}/>{text}</div>
}

function ExampleTicker() {
  const [index, setIndex] = useState(0)
  useEffect(() => {
    const timer = window.setInterval(() => setIndex(current => (current + 1) % exampleIncidents.length), 3600)
    return () => window.clearInterval(timer)
  }, [])
  const item = exampleIncidents[index]
  return <div className="auth-ticker auth-rise-4" aria-hidden="true">
    <Zap size={16}/>
    <div className="auth-ticker-text" key={item.id}><span className="auth-mono">{item.id}</span><span>{item.text}</span></div>
    <span className={`auth-ticker-badge is-${item.tone}`}>{item.badge}</span>
  </div>
}

function AuthLayout({ children, footer, showStatus = true }: { children: ReactNode; footer?: ReactNode; showStatus?: boolean }) {
  return <div className="auth-page">
    <aside className="auth-aside">
      <svg className="auth-grid" aria-hidden="true" viewBox="0 0 640 1024" fill="none" preserveAspectRatio="xMidYMid slice">
        <defs><pattern id="auth-grid-pattern" width="48" height="48" patternUnits="userSpaceOnUse"><path d="M 48 0 L 0 0 0 48" stroke="#94A3B8" strokeWidth="0.75"/></pattern></defs>
        <rect width="640" height="1024" fill="url(#auth-grid-pattern)"/>
        <circle className="auth-orbit" cx="520" cy="180" r="220" stroke="#1D4ED8" strokeDasharray="6 8"/>
      </svg>
      <div className="auth-brand-bar auth-rise-1">
        <div className="auth-brand"><span className="auth-logo"><ShieldCheck size={22}/></span><div><strong>ResolveIT</strong><small>Enterprise Incident &amp; SLA Hub</small></div></div>
        {showStatus && <SystemStatus/>}
      </div>
      <div className="auth-story">
        <div className="auth-headline auth-rise-2">
          <span>Intelligent IT Service Operations</span>
          <p className="auth-headline-title">Every incident, routed in milliseconds.</p>
          <p>Unified triage, automated SLA countdowns, and role-based command centers for your 500-employee enterprise.</p>
        </div>
        <div className="auth-rise-3"><div className="auth-pipeline">
          <div className="auth-pipeline-heading"><span>Automated Triage Pipeline</span><span className="auth-mono">EXAMPLE</span></div>
          <svg viewBox="0 0 460 110" fill="none" role="img" aria-label="An alert goes through ResolveIT and is resolved within its SLA">
            <path className="auth-flow" d="M 76 55 L 178 55" stroke="#3B82F6" strokeWidth="2"/>
            <path className="auth-flow" d="M 242 55 L 344 55" stroke="#22C55E" strokeWidth="2"/>
            <rect x="12" y="25" width="64" height="60" rx="10" fill="#0F172A" stroke="#475569" strokeWidth="1.5"/>
            <circle cx="44" cy="46" r="10" fill="#FEE2E2"/><circle cx="44" cy="46" r="4" fill="#B91C1C"/>
            <text x="44" y="73" textAnchor="middle" fill="#F8FAFC" fontSize="11" fontWeight="600">Alert</text>
            <circle className="auth-orbit" cx="210" cy="55" r="34" stroke="#1D4ED8" strokeWidth="1.5" strokeDasharray="5 5"/>
            <rect x="182" y="27" width="56" height="56" rx="12" fill="#1D4ED8"/>
            <path d="M 210 42 L 220 46.5 V 54.5 C 220 60.8 215.7 66.5 210 68.5 C 204.3 66.5 200 60.8 200 54.5 V 46.5 L 210 42 Z" fill="#FFFFFF"/>
            <rect x="344" y="25" width="104" height="60" rx="10" fill="#0F172A" stroke="#15803D" strokeWidth="1.5"/>
            <circle cx="368" cy="55" r="10" fill="#DCFCE7"/>
            <path d="M 364 55 L 367 58 L 373 52" stroke="#15803D" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"/>
            <text x="411" y="59" textAnchor="middle" fill="#F8FAFC" fontSize="11" fontWeight="700">SLA Met</text>
          </svg>
        </div></div>
        <ExampleTicker/>
      </div>
      <div className="auth-compliance auth-rise-4"><BadgeCheck size={16}/>Role-based access · Full audit trail</div>
    </aside>
    <main className="auth-main"><div className="auth-stage">
      <div className="auth-card">{children}</div>
      {footer}
      <p className="auth-note">Provisioned by IT Administration · Service Desk ext. 4400</p>
    </div></main>
  </div>
}

function Heading({ title, text, children }: { title: string; text: string; children?: ReactNode }) {
  return <header className="auth-heading"><div><h1>{title}</h1><p>{text}</p></div>{children}</header>
}

function Notice({ kind, children }: { kind: 'error' | 'success'; children: ReactNode }) {
  return <div className={`auth-notice is-${kind}`} role={kind === 'error' ? 'alert' : 'status'}>{kind === 'error' ? <CircleAlert size={18}/> : <CheckCircle2 size={18}/>}<div>{children}</div></div>
}

function EmailField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  return <div className="auth-field"><label htmlFor="auth-email">Corporate email</label>
    <div className="auth-input"><Mail size={16}/><input id="auth-email" type="email" autoComplete="username" placeholder="name@company.com" value={value} onChange={event => onChange(event.target.value)} required/></div>
  </div>
}

function PasswordField({ id, label, value, onChange, isNew = false, action }: { id: string; label: string; value: string; onChange: (value: string) => void; isNew?: boolean; action?: ReactNode }) {
  const [visible, setVisible] = useState(false)
  return <div className="auth-field"><div className="auth-label-row"><label htmlFor={id}>{label}</label>{action}</div>
    <div className="auth-input"><Lock size={16}/>
      <input id={id} type={visible ? 'text' : 'password'} autoComplete={isNew ? 'new-password' : 'current-password'} minLength={isNew ? 12 : undefined} value={value} onChange={event => onChange(event.target.value)} required/>
      <button type="button" aria-label={visible ? 'Hide password' : 'Show password'} onClick={() => setVisible(current => !current)}>{visible ? <EyeOff size={16}/> : <Eye size={16}/>}</button>
    </div>
  </div>
}

function SubmitButton({ busy, busyText, children }: { busy: boolean; busyText: string; children: ReactNode }) {
  return <button className="auth-primary" type="submit" disabled={busy}>{busy ? <>{busyText}<LoaderCircle className="auth-spin" size={16}/></> : children}</button>
}

/** First page of the app. */
export function ServerSetup({ onConnected }: { onConnected: (address: string) => void }) {
  const [address, setAddress] = useState(getServer())
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    const server = completeServerAddress(address)
    if (!server) { setError('Enter an address such as 192.168.0.100:5156 or resolveit.company.com.'); return }
    setBusy(true)
    try {
      const { data } = await axios.get(`${server}/health/ready`, { timeout: 8000 })
      if (data !== 'Healthy') throw new Error('Not a ResolveIT server.')
      setServer(server)
      onConnected(server)
    } catch {
      setError(`No ResolveIT server answered at ${server}. Check the address, that the server is running, and that this phone is on the right network.`)
      setBusy(false)
    }
  }
  return <AuthLayout showStatus={false}>
    <Heading title="Connect to ResolveIT" text="Enter the address of your company's ResolveIT server. Your IT team can tell you."/>
    <form className="auth-form" onSubmit={submit}>
      {error && <Notice kind="error">{error}</Notice>}
      <div className="auth-field"><label htmlFor="auth-server">Server address</label>
        <div className="auth-input"><Server size={16}/><input id="auth-server" inputMode="url" autoCapitalize="none" autoCorrect="off" spellCheck={false} placeholder="resolveit.company.com" value={address} onChange={event => setAddress(event.target.value)} required/></div>
      </div>
      <SubmitButton busy={busy} busyText="Connecting…">Connect<ArrowRight size={16}/></SubmitButton>
    </form>
  </AuthLayout>
}

export function Login<TUser>({ onLogin, onChangeServer }: { onLogin: (user: TUser, expiresAtUtc: string) => void; onChangeServer?: () => void }) {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [userType, setUserType] = useState<(typeof userTypes)[number] | null>(null)
  const chooseType = (item: (typeof userTypes)[number]) => {
    setUserType(item)
    document.getElementById('auth-email')?.focus()
  }
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    setBusy(true)
    try {
      const { data } = await api.post('/api/auth/login', { email, password })
      if (isApp) setToken(data.accessToken)
      onLogin(data.user, data.expiresAtUtc)
      navigate('/')
    } catch (requestError) {
      setBusy(false)
      const status = axios.isAxiosError(requestError) ? requestError.response?.status : undefined
      setError(status === 401 || status === 400 ? 'Invalid email or password' : 'ResolveIT cannot be reached right now. Try again in a moment.')
    }
  }
  return <AuthLayout footer={<div className="auth-types"><span>I am signing in as:</span>{userTypes.map(item =>
    <button type="button" key={item.name} aria-pressed={item === userType} onClick={() => chooseType(item)}>{item.name}</button>)}</div>}>
    <Heading title="Welcome back" text="Sign in to your ResolveIT command center.">{userType && <span className="auth-role"><userType.icon size={16}/>{userType.name}</span>}</Heading>
    <form className="auth-form" onSubmit={submit}>
      {error && <Notice kind="error">{error}</Notice>}
      <EmailField value={email} onChange={setEmail}/>
      <PasswordField id="auth-password" label="Password" value={password} onChange={setPassword} action={<Link to="/forgot-password" state={{ email }}>Forgot password?</Link>}/>
      <SubmitButton busy={busy} busyText="Authenticating…">Sign In to ResolveIT<ArrowRight size={16}/></SubmitButton>
      {onChangeServer && <button className="auth-secondary" type="button" onClick={onChangeServer}><Server size={16}/>Change server</button>}
    </form>
  </AuthLayout>
}

export function ForgotPassword() {
  const location = useLocation()
  const [email, setEmail] = useState((location.state as { email?: string } | null)?.email ?? '')
  const [message, setMessage] = useState('')
  const [resetUrl, setResetUrl] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setError('')
    setMessage('')
    setResetUrl('')
    setBusy(true)
    try {
      const { data } = await api.post('/api/auth/forgot-password', { email })
      setMessage(data.message)
      if (data.developmentResetUrl) setResetUrl(data.developmentResetUrl)
    } catch (requestError) {
      setError(serverMessage(requestError, 'Password recovery could not be started. Try again later.'))
    } finally { setBusy(false) }
  }
  return <AuthLayout>
    <Heading title="Reset your password" text="Enter your corporate email and we will send a time-limited reset link."/>
    <form className="auth-form" onSubmit={submit}>
      {error && <Notice kind="error">{error}</Notice>}
      {message && <Notice kind="success">{message}{resetUrl && <> <a href={isApp ? resetUrl.replace(/^https?:\/\/[^/]+/, '') : resetUrl}>Continue to password reset</a></>}</Notice>}
      <EmailField value={email} onChange={setEmail}/>
      <SubmitButton busy={busy} busyText="Sending…">Send Reset Link</SubmitButton>
      <Link className="auth-secondary" to="/"><ArrowLeft size={16}/>Back to Sign In</Link>
    </form>
  </AuthLayout>
}

export function PasswordSetup({ mode }: { mode: 'setup' | 'reset' }) {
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
      setError(serverMessage(requestError, 'Password could not be set. Request a new link.'))
    } finally { setSaving(false) }
  }
  return <AuthLayout>
    <Heading title={mode === 'setup' ? 'Set up your account' : 'Choose a new password'} text="Use at least 12 characters with upper and lower case letters, a number, and a symbol."/>
    {success ? <div className="auth-form"><Notice kind="success">{success}</Notice><a className="auth-primary" href="/">Go to sign in<ArrowRight size={16}/></a></div>
      : <form className="auth-form" onSubmit={submit}>
        {error && <Notice kind="error">{error}</Notice>}
        <PasswordField id="auth-new-password" label="New password" value={password} onChange={setPassword} isNew/>
        <PasswordField id="auth-confirm-password" label="Confirm password" value={confirmPassword} onChange={setConfirmPassword} isNew/>
        <SubmitButton busy={saving} busyText="Saving…">Save password</SubmitButton>
      </form>}
  </AuthLayout>
}

export function RequiredPasswordChange({ onLogout }: { onLogout: () => void }) {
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
    catch (requestError) { setError(serverMessage(requestError, 'Password could not be updated.')) }
    finally { setSaving(false) }
  }
  return <AuthLayout>
    <Heading title="Change your password" text="Your temporary password must be replaced before you can continue."/>
    {done ? <div className="auth-form"><Notice kind="success">Password updated. Sign in with your new password.</Notice><button type="button" className="auth-primary" onClick={onLogout}>Continue to sign in<ArrowRight size={16}/></button></div>
      : <form className="auth-form" onSubmit={submit}>
        {error && <Notice kind="error">{error}</Notice>}
        <PasswordField id="auth-current-password" label="Temporary password" value={currentPassword} onChange={setCurrentPassword}/>
        <PasswordField id="auth-new-password" label="New password" value={newPassword} onChange={setNewPassword} isNew/>
        <PasswordField id="auth-confirm-password" label="Confirm new password" value={confirmPassword} onChange={setConfirmPassword} isNew/>
        <SubmitButton busy={saving} busyText="Updating…">Update Password</SubmitButton>
      </form>}
  </AuthLayout>
}
