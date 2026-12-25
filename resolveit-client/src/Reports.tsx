import { useEffect, useMemo, useState } from 'react'
import axios from 'axios'
import { Download } from 'lucide-react'
import { api } from './api'
import './reports.css'

type ReportsSummary = {
  fromUtc: string
  toUtc: string
  totalIncidents: number
  resolvedIncidents: number
  reopenedIncidents: number
  meanTimeToResolveMinutes: number | null
  reopenedRate: number | null
  slaEvaluated: number
  slaBreaches: number
  slaCompliance: number | null
  problemRecords: number
  openProblemRecords: number
  changesCompleted: number
  changesInProgress: number
}

type ReportMetric = { label: string; value: string | number; tone: 'neutral' | 'orange' | 'blue' | 'green' }
type ReportType = 'sla' | 'incidents' | 'problems'
type Period = '7d' | '30d' | '90d' | 'custom'
type ReportRange = { fromUtc: string; toUtc: string }

const reportOptions: { value: ReportType; label: string }[] = [
  { value: 'sla', label: 'SLA Compliance & Breaches' },
  { value: 'incidents', label: 'Incident Performance' },
  { value: 'problems', label: 'Problems & Changes' },
]

function utcDateValue(date: Date) {
  return date.toISOString().slice(0, 10)
}

function getRange(period: Period, customFrom: string, customTo: string): ReportRange | null {
  if (period === 'custom') {
    if (!customFrom || !customTo || customFrom > customTo) return null
    return {
      fromUtc: new Date(`${customFrom}T00:00:00.000Z`).toISOString(),
      toUtc: new Date(`${customTo}T23:59:59.999Z`).toISOString(),
    }
  }

  const days = Number.parseInt(period, 10)
  const today = new Date()
  const end = new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), today.getUTCDate(), 23, 59, 59, 999))
  const start = new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), today.getUTCDate()))
  start.setUTCDate(start.getUTCDate() - days + 1)
  return { fromUtc: start.toISOString(), toUtc: end.toISOString() }
}

function displayDate(value: string) {
  return new Intl.DateTimeFormat(undefined, { month: 'short', day: '2-digit', timeZone: 'UTC' }).format(new Date(value))
}

function formatDuration(minutes: number | null) {
  if (minutes === null) return '—'
  const roundedMinutes = Math.round(minutes)
  const hours = Math.floor(roundedMinutes / 60)
  const remainder = roundedMinutes % 60
  if (hours === 0) return `${remainder}m`
  return remainder === 0 ? `${hours}h` : `${hours}h ${remainder}m`
}

function getErrorMessage(error: unknown) {
  if (axios.isAxiosError(error)) {
    const message = error.response?.data?.detail || error.response?.data?.message
    if (typeof message === 'string') return message
    return error.message || 'Report data could not be loaded.'
  }
  return error instanceof Error ? error.message : 'Report data could not be loaded.'
}

function getMetrics(report: ReportType, data: ReportsSummary | null): ReportMetric[] {
  if (!data) return []
  if (report === 'incidents') return [
    { label: 'Total Incidents', value: data.totalIncidents, tone: 'blue' },
    { label: 'SLA Compliance', value: data.slaCompliance === null ? '—' : `${data.slaCompliance}%`, tone: 'green' },
    { label: 'SLA Breaches', value: data.slaBreaches, tone: 'orange' },
    { label: 'Reopened Rate', value: data.reopenedRate === null ? '—' : `${data.reopenedRate}%`, tone: 'neutral' },
  ]
  if (report === 'problems') return [
    { label: 'Problem Records', value: data.problemRecords, tone: 'blue' },
    { label: 'Open Problems', value: data.openProblemRecords, tone: 'orange' },
    { label: 'Changes Completed', value: data.changesCompleted, tone: 'green' },
    { label: 'Changes In Progress', value: data.changesInProgress, tone: 'neutral' },
  ]
  return [
    { label: 'Mean Time to Resolve', value: formatDuration(data.meanTimeToResolveMinutes), tone: 'neutral' },
    { label: 'Reopened Rate', value: data.reopenedRate === null ? '—' : `${data.reopenedRate}%`, tone: 'orange' },
    { label: 'Problem Records', value: data.problemRecords, tone: 'blue' },
    { label: 'Changes Completed', value: data.changesCompleted, tone: 'green' },
  ]
}

function escapeCsv(value: string | number) {
  return `"${String(value).replaceAll('"', '""')}"`
}

export function Reports() {
  const [report, setReport] = useState<ReportType>('sla')
  const [period, setPeriod] = useState<Period>('30d')
  const [customFrom, setCustomFrom] = useState(() => utcDateValue(new Date(Date.now() - 29 * 86400000)))
  const [customTo, setCustomTo] = useState(() => utcDateValue(new Date()))
  const [data, setData] = useState<ReportsSummary | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const range = useMemo(() => getRange(period, customFrom, customTo), [period, customFrom, customTo])
  const rangeError = range ? '' : 'Choose a valid date range to view report data.'
  const metrics = getMetrics(report, range ? data : null)
  const selectedReport = reportOptions.find(option => option.value === report)?.label ?? 'Reports'

  useEffect(() => {
    if (!range) {
      // oxlint-disable-next-line react/set-state-in-effect -- Stop loading when a custom date is cleared.
      setLoading(false)
      return
    }

    let active = true
    // oxlint-disable-next-line react/set-state-in-effect -- Load server report data when filters change.
    setLoading(true)
    api.get<ReportsSummary>('/api/reports/summary', { params: range })
      .then(response => {
        if (active) {
          setData(response.data)
          setError('')
        }
      })
      .catch(requestError => {
        if (active) {
          setData(null)
          setError(getErrorMessage(requestError))
        }
      })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [range])

  const exportCsv = () => {
    if (!data || !range) return
    const rows = [
      ['Report', selectedReport],
      ['Period start (UTC)', range.fromUtc],
      ['Period end (UTC)', range.toUtc],
      [],
      ['Metric', 'Value'],
      ...metrics.map(metric => [metric.label, metric.value]),
      [],
      ['Additional metric', 'Value'],
      ['Total incidents', data.totalIncidents],
      ['Resolved incidents', data.resolvedIncidents],
      ['Reopened incidents', data.reopenedIncidents],
      ['SLA-evaluated incidents', data.slaEvaluated],
      ['SLA breaches', data.slaBreaches],
      ['SLA compliance (%)', data.slaCompliance ?? 'No data'],
    ]
    const csv = rows.map(row => row.map(value => escapeCsv(value ?? '')).join(',')).join('\r\n')
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    const anchor = document.createElement('a')
    anchor.href = url
    anchor.download = 'resolveit-report.csv'
    document.body.appendChild(anchor)
    anchor.click()
    anchor.remove()
    window.setTimeout(() => URL.revokeObjectURL(url), 1000)
  }

  const periodLabel = period === 'custom' && range
    ? `${displayDate(range.fromUtc)} – ${displayDate(range.toUtc)}`
    : period === 'custom'
      ? 'Choose custom dates'
      : `Last ${Number.parseInt(period, 10)} days (${range ? displayDate(range.fromUtc) : ''} – ${range ? displayDate(range.toUtc) : ''})`

  return <section className="reports-page">
    <div className="reports-heading">
      <div>
        <h1>ITSM Analytics &amp; Reports</h1>
        <p>Exportable executive reports across incident volume, MTTR, SLA compliance, and reopened tickets</p>
      </div>
      <button className="reports-heading-export" type="button" onClick={exportCsv} disabled={!data || loading}>
        <Download size={16}/> Export
      </button>
    </div>

    <div className="reports-toolbar">
      <label className="reports-select-wrap">
        <span className="sr-only">Report type</span>
        <select aria-label="Report type" value={report} onChange={event => setReport(event.target.value as ReportType)}>
          {reportOptions.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
        </select>
      </label>
      <label className="reports-select-wrap period-select-wrap">
        <span className="sr-only">Report period</span>
        <select aria-label="Report period" value={period} onChange={event => setPeriod(event.target.value as Period)}>
          <option value="7d">Last 7 days</option>
          <option value="30d">{periodLabel && period === '30d' ? periodLabel : 'Last 30 days'}</option>
          <option value="90d">Last 90 days</option>
          <option value="custom">Custom range</option>
        </select>
      </label>
      <button className="reports-export-button" type="button" onClick={exportCsv} disabled={!data || loading}>
        <Download size={15}/> Export CSV
      </button>
    </div>

    {period === 'custom' && <div className="reports-custom-dates">
      <label>From<input type="date" aria-label="Report start date" value={customFrom} max={customTo} onChange={event => setCustomFrom(event.target.value)}/></label>
      <label>To<input type="date" aria-label="Report end date" value={customTo} min={customFrom} onChange={event => setCustomTo(event.target.value)}/></label>
    </div>}

    {(error || rangeError) && <div className="reports-error" role="alert">{error || rangeError}</div>}
    <div className="reports-kpis" aria-live="polite">
      {metrics.map(metric => <article className="reports-kpi" key={metric.label}>
        <span>{metric.label}</span>
        <strong className={`reports-kpi-value tone-${metric.tone}`}>{loading ? '…' : metric.value}</strong>
      </article>)}
      {!loading && !error && !rangeError && metrics.length === 0 && <div className="reports-empty">No report data is available for this period.</div>}
    </div>
  </section>
}
