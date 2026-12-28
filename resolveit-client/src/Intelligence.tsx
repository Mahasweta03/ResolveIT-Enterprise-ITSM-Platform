import { useEffect, useMemo, useState, type ReactNode } from 'react'
import axios from 'axios'
import { Link } from 'react-router-dom'
import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { api } from './api'
import './intelligence.css'

type Reference = { id: string; ticketNumber: string }
type RecurringText = { text: string; count: number; applications: string[] }
type GroupMetric = { name: string; count: number; averageResolutionHours: number | null }
type Data = {
  fromUtc: string
  toUtc: string
  weeks: number
  teams: { id: string; name: string }[]
  allTeams: boolean
  demoIncidents: number
  analyzedIncidents: number
  totals: { incidents: number; previous: number; open: number; finished: number; averageResolutionHours: number | null }
  trend: { fromUtc: string; days: number; count: number }[]
  priorities: GroupMetric[]
  categories: GroupMetric[]
  applications: { name: string | null; count: number; previous: number; open: number; highPriority: number; averageResolutionHours: number | null }[]
  hotspots: { application: string; category: string; count: number }[]
  patterns: { title: string; category: string; count: number; applications: string[]; firstUtc: string; lastUtc: string; rootCause: string | null; hasProblemRecord: boolean; incidents: Reference[] }[]
  errors: RecurringText[]
  rootCauses: RecurringText[]
  methods: RecurringText[]
  resolutions: { resolution: string; rootCause: string | null; application: string | null; incident: Reference; similarIncidents: number; hours: number | null }[]
  gaps: { finished: number; withoutRootCause: number; withoutSteps: number; withoutApplication: number; patternsWithoutProblem: number }
}
type Statement = { text: string; sources: number[] }
type Summary = {
  patterns: Statement[]
  rootCauses: Statement[]
  services: Statement[]
  prevention: Statement[]
  investigate: Statement[]
  sources: { number: number; type: 'Metric' | 'Incident' | 'Problem' | 'Document'; sourceId: string | null; title: string; pageNumber: number | null; quotes: string[] }[]
  removedStatements: number
  model: string
  createdAtUtc: string
}
type Filter = { weeks: number; teamId?: string }

const url = '/api/ai/intelligence'
const summaryParts = [
  ['patterns', 'Major incident patterns'], ['rootCauses', 'Repeated root causes'], ['services', 'Frequently affected services'],
  ['prevention', 'Potential preventive measures'], ['investigate', 'Areas requiring investigation'],
] as const

const date = (value: string) => new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' }).format(new Date(value))
const fullDate = (value: string) => new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(value))
const hours = (value: number | null) => value === null ? '—' : `${value.toLocaleString()} h`
const endOf = (point: { fromUtc: string; days: number }) => new Date(new Date(point.fromUtc).getTime() + (point.days - 1) * 86400000).toISOString()

function errorText(error: unknown, fallback: string) {
  const message = axios.isAxiosError(error) && error.response?.data?.message
  return typeof message === 'string' ? message : fallback
}

export function Intelligence() {
  const [filter, setFilter] = useState<Filter>({ weeks: 13 })
  const [result, setResult] = useState<{ filter: Filter; data?: Data; error?: string } | null>(null)
  // Results of an older filter are not shown under the new one.
  const current = result?.filter === filter ? result : null
  const data = current?.data
  const [teams, setTeams] = useState<Data['teams']>([])

  useEffect(() => {
    let active = true
    api.get<Data>(url, { params: filter }).then(response => {
      if (!active) return
      setResult({ filter, data: response.data })
      setTeams(response.data.teams)
    })
      .catch(error => { if (active) setResult({ filter, error: errorText(error, 'The metrics could not be loaded.') }) })
    return () => { active = false }
  }, [filter])

  return <section className="intel">
    <div className="intel-filters">
      <select aria-label="Period" value={filter.weeks} onChange={event => setFilter({ ...filter, weeks: Number(event.target.value) })}>
        <option value={4}>Last 4 weeks</option><option value={13}>Last 13 weeks</option><option value={26}>Last 26 weeks</option><option value={52}>Last 52 weeks</option>
      </select>
      {(teams.length > 1 || filter.teamId) && <select aria-label="Team" value={filter.teamId ?? ''} onChange={event => setFilter({ ...filter, teamId: event.target.value || undefined })}>
        <option value="">All my teams</option>{teams.map(team => <option key={team.id} value={team.id}>{team.name}</option>)}
      </select>}
      {data && <span>{data.allTeams ? 'All teams' : 'Only incidents you have access to'} · created {fullDate(data.fromUtc)} – {fullDate(data.toUtc)}</span>}
    </div>
    {!current && <p role="status">Loading metrics…</p>}
    {current?.error && <p className="intel-error" role="alert">{current.error}</p>}
    {data && (data.totals.incidents === 0 ? <p className="intel-card">No incidents were created in this period.</p>
      : <Dashboard key={`${filter.weeks}-${filter.teamId}`} data={data} filter={filter}/>)}
  </section>
}

function Dashboard({ data, filter }: { data: Data; filter: Filter }) {
  const { totals, gaps } = data
  return <>
    {data.demoIncidents > 0 && <p className="intel-note">{data.demoIncidents} of {totals.incidents} incidents are invented demo data.</p>}
    <div className="intel-tiles">
      <Tile label="Incidents" value={totals.incidents.toLocaleString()} note={`${totals.previous.toLocaleString()} in the ${data.weeks} weeks before`}/>
      <Tile label="Still open" value={totals.open.toLocaleString()} note={`${totals.finished.toLocaleString()} finished`}/>
      <Tile label="Average resolution time" value={hours(totals.averageResolutionHours)} note="Finished incidents"/>
      <Tile label="Recurring patterns" value={String(data.patterns.length)} note={data.patterns.length >= 10 ? 'The ten largest are shown' : 'Groups of similar incidents'}/>
    </div>

    <SummaryCard filter={filter}/>

    <h2>Incident trends</h2>
    <IncidentTrend points={data.trend}/>
    <div className="intel-grid">
      <Card title="Priority distribution"><Bars items={data.priorities.map(item => ({ name: item.name, count: item.count, detail: `Average resolution ${hours(item.averageResolutionHours)}` }))}/></Card>
      <Card title="Category distribution"><Bars items={data.categories.map(item => ({ name: item.name, count: item.count, detail: `Average resolution ${hours(item.averageResolutionHours)}` }))}/></Card>
    </div>

    <h2>Recurring incident patterns</h2>
    <Card title="Similar incidents" note={`Grouped by shared words in title and error message${totals.incidents > data.analyzedIncidents ? `, newest ${data.analyzedIncidents} incidents only` : ''}`}>
      {data.patterns.length === 0 ? <Empty/> : <Bars items={data.patterns.map(item => ({
        name: item.title, count: item.count, detail: `${item.category} · ${item.applications.join(', ') || 'No application recorded'} · ${date(item.firstUtc)} – ${date(item.lastUtc)}`,
        more: <>
          <p><b>Recorded cause:</b> {item.rootCause ?? 'None'}</p>
          <p><b>Problem record:</b> {item.hasProblemRecord ? 'Approved record exists' : 'No approved record you can read'}</p>
          <p>{item.incidents.map(incident => <Link key={incident.id} to={`/incidents/${incident.id}`}>{incident.ticketNumber}</Link>)}{item.count > item.incidents.length && ` and ${item.count - item.incidents.length} more`}</p>
        </>,
      }))}/>}
    </Card>
    <Card title="Recurring error messages"><Texts items={data.errors}/></Card>

    <h2>Root cause trends</h2>
    <Card title="Root cause frequency"><Texts items={data.rootCauses}/></Card>

    <h2>Application intelligence</h2>
    <Card title="Incidents by application" note={`Compared with the ${data.weeks} weeks before`}>
      <Bars items={data.applications.map(item => ({
        name: item.name ?? 'No application recorded', count: item.count,
        detail: `${item.previous} before · ${item.open} open · ${item.highPriority} P1 or P2 · average resolution ${hours(item.averageResolutionHours)}`,
      }))}/>
    </Card>
    <Card title="Technical hotspots" note="Application and category combinations with more than one incident">
      {data.hotspots.length === 0 ? <Empty/> : <Bars items={data.hotspots.map(item => ({ name: `${item.application}: ${item.category}`, count: item.count }))}/>}
    </Card>

    <h2>Resolution intelligence</h2>
    <Card title="Frequent troubleshooting steps"><Texts items={data.methods}/></Card>
    <Card title="Successful past resolutions" note="From finished incidents that were never reopened">
      {data.resolutions.length === 0 ? <Empty/> : <ul className="intel-resolutions">{data.resolutions.map(item => <li key={item.incident.id}>
        <p>{item.resolution}</p>
        <small>{item.rootCause && <>Cause: {item.rootCause}<br/></>}<Link to={`/incidents/${item.incident.id}`}>{item.incident.ticketNumber}</Link>{item.application && ` · ${item.application}`} · {item.similarIncidents} similar incidents · solved in {hours(item.hours)}</small>
      </li>)}</ul>}
    </Card>
    <Card title="Knowledge gaps" note={`${gaps.finished} finished incidents`}>
      <Bars max={gaps.finished} items={[
        { name: 'Finished without a root cause', count: gaps.withoutRootCause }, { name: 'Finished without troubleshooting steps', count: gaps.withoutSteps },
        { name: 'Finished without an application', count: gaps.withoutApplication }]}/>
      <p>{gaps.patternsWithoutProblem} recurring patterns have no approved problem record you can read.</p>
    </Card>
  </>
}

export function Tile({ label, value, note }: { label: string; value: string; note: string }) {
  return <div className="intel-card intel-tile"><span>{label}</span><strong>{value}</strong><small>{note}</small></div>
}

export function Card({ title, note, children }: { title: string; note?: string; children: ReactNode }) {
  return <section className="intel-card"><h3>{title}</h3>{note && <small>{note}</small>}{children}</section>
}

const Empty = () => <p className="intel-muted">Nothing happened more than once in this period.</p>

const Texts = ({ items }: { items: RecurringText[] }) => items.length === 0 ? <Empty/>
  : <Bars items={items.map(item => ({ name: item.text, count: item.count, detail: item.applications.join(', ') }))}/>

/** A ranked list with a bar under each name. Long names stay readable, and every value is printed, so it needs no tooltip. */
export function Bars({ items, max }: { items: { name: string; count: number; detail?: string; more?: ReactNode }[]; max?: number }) {
  const largest = Math.max(max ?? 0, ...items.map(item => item.count), 1)
  return <ul className="intel-bars">{items.map((item, index) => <li key={index}>
    <div className="intel-bar-head"><span>{item.name}</span><b>{item.count.toLocaleString()}</b></div>
    <div className="intel-bar" aria-hidden="true"><i style={{ width: `${item.count / largest * 100}%` }}/></div>
    {item.detail && <small>{item.detail}</small>}
    {item.more && <details><summary>Details</summary>{item.more}</details>}
  </li>)}</ul>
}

function IncidentTrend({ points }: { points: Data['trend'] }) {
  const weekly = points[0]?.days === 7
  const rows = useMemo(() => points.map(point => ({
    label: date(point.fromUtc), range: point.days === 1 ? date(point.fromUtc) : `${date(point.fromUtc)} – ${date(endOf(point))}`, count: point.count,
  })), [points])
  return <Trend title={weekly ? 'New incidents per week' : 'New incidents per day'} unit="New incidents" rows={rows}/>
}

export function Trend({ title, unit, rows }: { title: string; unit: string; rows: { label: string; range: string; count: number }[] }) {
  return <Card title={title}>
    <div className="intel-chart"><ResponsiveContainer width="100%" height="100%">
      <AreaChart data={rows} margin={{ top: 10, right: 14, bottom: 0, left: -18 }}>
        <CartesianGrid vertical={false} stroke="#e6eaf0"/>
        <XAxis dataKey="label" tickLine={false} axisLine={{ stroke: '#d5dce6' }} tick={{ fontSize: 12, fill: '#5b6b80' }} minTickGap={28}/>
        <YAxis allowDecimals={false} tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: '#5b6b80' }}/>
        <Tooltip cursor={{ stroke: '#94a3b8' }} formatter={value => [value, unit]} labelFormatter={(_, payload) => payload[0]?.payload.range ?? ''}/>
        <Area type="linear" dataKey="count" stroke="#257de0" strokeWidth={2} fill="#257de0" fillOpacity={0.1} activeDot={{ r: 5, stroke: '#fff', strokeWidth: 2 }}/>
      </AreaChart>
    </ResponsiveContainer></div>
    <details><summary>Show as table</summary><table><thead><tr><th>Period</th><th>{unit}</th></tr></thead>
      <tbody>{rows.map(row => <tr key={row.range}><td>{row.range}</td><td>{row.count}</td></tr>)}</tbody></table></details>
  </Card>
}

function SummaryCard({ filter }: { filter: Filter }) {
  const [summary, setSummary] = useState<Summary | null>(null)
  const [running, setRunning] = useState(false)
  const [error, setError] = useState('')
  const [sourcesOpen, setSourcesOpen] = useState(false)

  const create = async () => {
    setRunning(true)
    setError('')
    try {
      setSummary((await api.post<Summary>(`${url}/summary`, filter)).data)
    } catch (requestError) {
      setError(errorText(requestError, 'The summary could not be created. Try again.'))
    } finally {
      setRunning(false)
    }
  }
  const show = (number: number) => {
    setSourcesOpen(true)
    window.requestAnimationFrame(() => document.getElementById(`intel-source-${number}`)?.scrollIntoView({ block: 'nearest' }))
  }

  return <section className="intel-card intel-summary" aria-busy={running}>
    <div className="intel-summary-head"><h3>AI operational summary</h3>
      <button type="button" disabled={running} onClick={() => void create()}>{running ? 'Writing…' : summary ? 'Write again' : 'Write summary'}</button></div>
    {running && <p className="ai-progress" role="status"><span className="ai-spinner" aria-hidden="true"/>Reading the metrics and checking every statement…</p>}
    {error && <p className="intel-error" role="alert">{error}</p>}
    {!summary && !running && !error && <p className="intel-muted">Explains the numbers on this page. Every statement shows its source.</p>}
    {summary && <>
      <p className="intel-note">Written by AI from the metrics below. Check it before you act.</p>
      {summaryParts.map(([key, title]) => <div key={key}><h4>{title}</h4>
        {summary[key].length === 0 ? <p className="intel-muted">No statement could be supported.</p>
          : <ul>{summary[key].map((item, index) => <li key={index}>{item.text} {item.sources.map(number =>
            <button type="button" key={number} className="ai-cite" aria-label={`Show source ${number}`} onClick={() => show(number)}>{number}</button>)}</li>)}</ul>}
      </div>)}
      <details open={sourcesOpen} onToggle={event => setSourcesOpen(event.currentTarget.open)}>
        <summary>Sources ({summary.sources.length})</summary>
        <ol>{summary.sources.map(source => <li key={source.number} id={`intel-source-${source.number}`}>
          <b>{source.type}:</b> {source.type === 'Incident' ? <Link to={`/incidents/${source.sourceId}`}>{source.title}</Link> : source.title}{source.pageNumber && `, page ${source.pageNumber}`}
          {source.quotes.map((quote, index) => <blockquote key={index}>{quote}</blockquote>)}
        </li>)}</ol>
      </details>
      <small>{summary.removedStatements > 0 && `${summary.removedStatements} drafted statement(s) were removed because no source supported them. `}{summary.model} · {new Date(summary.createdAtUtc).toLocaleString()}</small>
    </>}
  </section>
}
