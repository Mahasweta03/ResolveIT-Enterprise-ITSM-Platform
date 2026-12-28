import { useEffect, useState } from 'react'
import { api } from './api'
import { Bars, Card, Tile, Trend } from './Intelligence'

type FeedbackType = 'Helpful' | 'Unhelpful' | 'IncorrectAnswer' | 'MissingInformation' | 'IncorrectCitation'
type Data = {
  days: number
  totals: { questions: number; investigations: number; summaries: number; searches: number; calls: number; failedCalls: number; embeddingTokens: number; inputTokens: number; outputTokens: number }
  latencies: { name: string; count: number; medianMs: number; p95Ms: number; maxMs: number }[]
  daily: { dateUtc: string; questions: number; failedCalls: number }[]
  failures: { operation: string; failure: string; count: number }[]
  indexing: { failedDocuments: number; waitingDocuments: number; failedRecords: number; failedCalls: number }
  feedback: {
    types: { type: FeedbackType; count: number }[]
    weeks: { fromUtc: string; helpful: number; problems: number }[]
    comments: { createdAtUtc: string; responseType: string; type: FeedbackType; comments: string }[]
  }
  deniedRequests: number
}

const typeNames: Record<FeedbackType, string> = {
  Helpful: 'Helpful', Unhelpful: 'Not helpful', IncorrectAnswer: 'Incorrect answer', MissingInformation: 'Missing information', IncorrectCitation: 'Incorrect citation',
}
const failureNames: Record<string, string> = {
  Unreachable: 'AI service not reachable', TimedOut: 'Took too long', Unauthorized: 'Wrong internal key', InvalidResponse: 'Unusable response',
  DocumentRejected: 'Document rejected', DependencyUnavailable: 'AI model or vector database not available',
}
const day = (value: string) => new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' }).format(new Date(value))
const duration = (ms: number) => ms < 1000 ? `${ms} ms` : `${(ms / 1000).toLocaleString(undefined, { maximumFractionDigits: 1 })} s`
const number = (value: number) => value.toLocaleString()

export function AiMonitoring() {
  const [days, setDays] = useState(30)
  const [result, setResult] = useState<{ days: number; data?: Data } | null>(null)
  const current = result?.days === days ? result : null
  const data = current?.data

  useEffect(() => {
    let active = true
    api.get<Data>('/api/ai/monitoring', { params: { days } }).then(response => { if (active) setResult({ days, data: response.data }) })
      .catch(() => { if (active) setResult({ days }) })
    return () => { active = false }
  }, [days])

  return <section className="intel">
    <div className="intel-filters">
      <select aria-label="Period" value={days} onChange={event => setDays(Number(event.target.value))}>
        <option value={7}>Last 7 days</option><option value={30}>Last 30 days</option><option value={90}>Last 90 days</option>
      </select>
      <span>Numbers only. Questions and user names are not stored here. Days are in UTC.</span>
    </div>
    {!current && <p role="status">Loading monitoring data…</p>}
    {current && !data && <p className="intel-error" role="alert">The monitoring data could not be loaded.</p>}
    {data && <Monitoring data={data}/>}
  </section>
}

function Monitoring({ data }: { data: Data }) {
  const { totals, indexing, feedback } = data
  const ratings = feedback.types.reduce((sum, item) => sum + item.count, 0)
  const helpful = feedback.types.find(item => item.type === 'Helpful')?.count ?? 0
  return <>
    <div className="intel-tiles">
      <Tile label="Questions" value={number(totals.questions)} note={`${number(totals.investigations)} investigations · ${number(totals.summaries)} summaries`}/>
      <Tile label="Failed AI calls" value={number(totals.failedCalls)} note={`of ${number(totals.calls)} calls`}/>
      <Tile label="Rated helpful" value={ratings === 0 ? '—' : `${Math.round(helpful / ratings * 100)}%`} note={`${number(ratings)} ratings`}/>
      <Tile label="Denied requests" value={number(data.deniedRequests)} note="See the audit history"/>
    </div>

    <h2>Use</h2>
    <Trend title="Questions per day" unit="Questions" rows={data.daily.map(item => ({ label: day(item.dateUtc), range: day(item.dateUtc), count: item.questions }))}/>
    <Card title="Tokens" note="Counted by the AI provider. The local search model needs none. Calls that failed may be missing.">
      <table><thead><tr><th>Kind</th><th>Tokens</th></tr></thead><tbody>
        <tr><td>Embeddings</td><td>{number(totals.embeddingTokens)}</td></tr>
        <tr><td>Language model, input</td><td>{number(totals.inputTokens)}</td></tr>
        <tr><td>Language model, output</td><td>{number(totals.outputTokens)}</td></tr>
      </tbody></table>
    </Card>

    <h2>Speed</h2>
    <Card title="Response times" note="Successful calls. 95% were at least as fast as the value in that column.">
      {data.latencies.length === 0 ? <p className="intel-muted">No calls in this period.</p>
        : <div className="intel-scroll"><table className="intel-wide"><thead><tr><th>Step</th><th>Calls</th><th>Median</th><th>95%</th><th>Slowest</th></tr></thead>
          <tbody>{data.latencies.map(item => <tr key={item.name}><td>{item.name}</td><td>{number(item.count)}</td><td>{duration(item.medianMs)}</td><td>{duration(item.p95Ms)}</td><td>{duration(item.maxMs)}</td></tr>)}</tbody></table></div>}
    </Card>

    <h2>Failures</h2>
    <div className="intel-grid">
      <Card title="Failed AI calls">{data.failures.length === 0 ? <p className="intel-muted">No failures in this period.</p>
        : <Bars items={data.failures.map(item => ({ name: failureNames[item.failure] ?? item.failure, count: item.count, detail: item.operation }))}/>}</Card>
      <Card title="Search index" note="Failed and waiting items are the present state">
        <Bars items={[{ name: 'Documents that could not be indexed', count: indexing.failedDocuments }, { name: 'Tickets and problems that could not be indexed', count: indexing.failedRecords },
          { name: 'Documents waiting', count: indexing.waitingDocuments }, { name: 'Failed index calls in this period', count: indexing.failedCalls }]}/>
      </Card>
    </div>

    <h2>Feedback</h2>
    <div className="intel-grid">
      <Card title="Ratings by type"><Bars items={feedback.types.map(item => ({ name: typeNames[item.type], count: item.count }))}/></Card>
      <Card title="Trend"><div className="intel-scroll"><table><thead><tr><th>7 days from</th><th>Helpful</th><th>Problems</th></tr></thead>
        <tbody>{feedback.weeks.map(item => <tr key={item.fromUtc}><td>{day(item.fromUtc)}</td><td>{item.helpful}</td><td>{item.problems}</td></tr>)}</tbody></table></div></Card>
    </div>
    <Card title="Newest comments" note="Sensitive data is removed. The authors are not shown.">
      {feedback.comments.length === 0 ? <p className="intel-muted">No comments in this period.</p>
        : <ul className="intel-resolutions">{feedback.comments.map((item, index) => <li key={index}><p>{item.comments}</p>
          <small>{typeNames[item.type]} · {item.responseType} · {day(item.createdAtUtc)}</small></li>)}</ul>}
    </Card>
  </>
}
