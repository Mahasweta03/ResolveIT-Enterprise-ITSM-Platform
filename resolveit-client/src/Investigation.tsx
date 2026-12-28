import { useCallback, useEffect, useState, type ReactNode } from 'react'
import axios from 'axios'
import { Link } from 'react-router-dom'
import { api } from './api'
import { AiFeedback, type FeedbackValue } from './AiFeedback'
import { DemoBadge } from './SimilarIncidents'
import './investigation.css'

type CitedText = { text: string; sources: number[] }
type Source = {
  number: number
  type: 'CurrentIncident' | 'WorkNote' | 'Document' | 'Incident' | 'Problem'
  sourceId: string
  title: string
  reference: string | null
  pageNumber: number | null
  relevance: string | null
  quotes: string[]
  isDemoData: boolean
}
type Report = {
  summary: { issue: CitedText | null; symptoms: CitedText[]; application: string | null; priority: string }
  similarIncidents: { id: string; ticketNumber: string; title: string; explanation: CitedText | null; rootCause: string | null; resolution: string | null; relevanceScore: number; isDemoData: boolean }[]
  potentialCauses: { text: string; sources: number[]; missingInformation: string[] }[]
  steps: { text: string; explanation: string; changesSystem: boolean; sources: number[] }[]
  sources: Source[]
  assessment: { evidenceStrength: string; evidenceExplanation: string; confidence: { level: string; explanation: string }; limitations: string[]; additionalInformation: string[] }
  recommendation: { nextAction: CitedText | null; escalation: CitedText[]; diagnostics: string[] }
}
type Response = {
  id: string
  createdAtUtc: string
  requestedBy: string
  model: string
  isOutdated: boolean
  report: Report
  myFeedback: FeedbackValue | null
}

const sourceNames: Record<Source['type'], string> = {
  CurrentIncident: 'This incident', WorkNote: 'Work notes', Document: 'Document', Incident: 'Past incident', Problem: 'Problem record',
}

function errorText(error: unknown, fallback: string) {
  const message = axios.isAxiosError(error) && error.response?.data?.message
  return typeof message === 'string' ? message : fallback
}

function Section({ title, open = false, children }: { title: string; open?: boolean; children: ReactNode }) {
  const [isOpen, setIsOpen] = useState(open)
  return <details className="ai-section" open={isOpen} onToggle={event => { if (event.target === event.currentTarget) setIsOpen(event.currentTarget.open) }}>
    <summary>{title}</summary><div>{children}</div>
  </details>
}

function Suggestions({ title, items }: { title: string; items: string[] }) {
  if (items.length === 0) return null
  return <><h4>{title}</h4><ul>{items.map((item, index) => <li key={index}>{item}</li>)}</ul></>
}

/** The report is shown as plain text only. It suggests; it has no button that changes the incident. */
export function Investigation({ incidentId }: { incidentId: string }) {
  const url = `/api/incidents/${incidentId}/investigations`
  const [data, setData] = useState<Response | null>(null)
  const [loading, setLoading] = useState(true)
  const [running, setRunning] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    // Loading a stored report is free. A new one is only written when the user asks for it.
    api.get<Response | ''>(`${url}/latest`)
      .then(response => { if (active) setData(response.data || null) })
      .catch(requestError => { if (active) setError(errorText(requestError, 'The last investigation could not be loaded.')) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [url])

  const investigate = async () => {
    setRunning(true)
    setError('')
    try {
      setData((await api.post<Response>(url)).data)
    } catch (requestError) {
      setError(errorText(requestError, 'The investigation failed. Try again.'))
    } finally {
      setRunning(false)
    }
  }

  return <section className="incident-detail-card ai-investigation" aria-busy={running}>
    <div className="incident-card-heading">
      <h2>AI Investigation</h2>
      <button type="button" className="primary ai-run" disabled={running || loading} onClick={() => void investigate()}>
        {running ? 'Investigating…' : data ? 'Regenerate' : 'Investigate with AI'}
      </button>
    </div>
    {running && <p className="ai-progress" role="status"><span className="ai-spinner" aria-hidden="true"/>Searching documents and past incidents, then checking every statement. This can take a minute.</p>}
    {error && <p className="incident-detail-error" role="alert">{error}</p>}
    {!data && !running && !loading && !error && <p className="incident-detail-empty">Get possible causes and next steps from documents, past incidents and problems you have access to.</p>}
    {data && <ReportView key={data.id} data={data} feedbackUrl={`${url}/${data.id}/feedback`}/>}
  </section>
}

function ReportView({ data, feedbackUrl }: { data: Response; feedbackUrl: string }) {
  const { summary, similarIncidents, potentialCauses, steps, sources, assessment, recommendation } = data.report
  const [sourcesOpen, setSourcesOpen] = useState(false)
  const showSource = useCallback((number: number) => {
    setSourcesOpen(true)
    // The list must be visible before the browser can scroll to it.
    window.requestAnimationFrame(() => document.getElementById(`ai-source-${number}`)?.scrollIntoView({ block: 'center' }))
  }, [])
  const cite = (numbers: number[]) => numbers.map(number =>
    <button type="button" key={number} className="ai-cite" title={sources[number - 1]?.title} aria-label={`Show source ${number}`} onClick={() => showSource(number)}>{number}</button>)
  const cited = (item: CitedText) => <>{item.text} {cite(item.sources)}</>
  const knowledge = sources.filter(source => source.type === 'Document' || source.type === 'Problem')

  return <div className="ai-report">
    <p className="ai-review" role="note"><b>Review before you act.</b> This report was written by AI and can be wrong. It has changed nothing.</p>
    {data.isOutdated && <p className="ai-outdated" role="note">The incident has changed since this report. Regenerate it to include the changes.</p>}
    <div className="ai-ratings">
      <span className={`ai-rating ai-rating-${assessment.evidenceStrength.toLowerCase()}`}>Evidence: {assessment.evidenceStrength}</span>
      <span className={`ai-rating ai-rating-${assessment.confidence.level.toLowerCase()}`}>Confidence: {assessment.confidence.level}</span>
    </div>

    <Section title="Incident Summary" open>
      <p>{summary.issue ? cited(summary.issue) : 'No summary could be verified.'}</p>
      {summary.symptoms.length > 0 && <><h4>Symptoms</h4><ul>{summary.symptoms.map((item, index) => <li key={index}>{cited(item)}</li>)}</ul></>}
      <p><b>Application:</b> {summary.application ?? 'Not recorded'} · <b>Priority:</b> {summary.priority}</p>
    </Section>

    <Section title="Final Recommendation" open>
      <p><b>Next action:</b> {recommendation.nextAction ? cited(recommendation.nextAction) : 'No action is supported by a source.'}</p>
      {recommendation.escalation.length > 0 && <><h4>Reasons to escalate</h4><ul>{recommendation.escalation.map((item, index) => <li key={index}>{cited(item)}</li>)}</ul></>}
      <Suggestions title="Diagnostics to collect (AI suggestion, no source)" items={recommendation.diagnostics}/>
    </Section>

    <Section title={`Potential Root Causes (${potentialCauses.length})`} open>
      {potentialCauses.length === 0 ? <p className="incident-detail-empty">No cause is supported by a source.</p>
        : <ol>{potentialCauses.map((item, index) => <li key={index}>{cited(item)}
          {item.missingInformation.length > 0 && <p className="ai-missing"><b>To confirm:</b> {item.missingInformation.join('; ')}</p>}
        </li>)}</ol>}
    </Section>

    <Section title={`Recommended Troubleshooting (${steps.length})`} open>
      {steps.length === 0 ? <p className="incident-detail-empty">No step is supported by a source.</p>
        : <ol>{steps.map((item, index) => <li key={index}>{cited(item)}
          {item.changesSystem && <span className="ai-approval">Changes a system: get approval first</span>}
          {item.explanation && <p>{item.explanation}</p>}
        </li>)}</ol>}
    </Section>

    <Section title={`Similar Historical Incidents (${similarIncidents.length})`}>
      {similarIncidents.length === 0 ? <p className="incident-detail-empty">No useful past incident was found.</p>
        : similarIncidents.map(item => <details className="ai-incident" key={item.id}>
          <summary><b>{item.ticketNumber}</b> {item.title} {item.isDemoData && <DemoBadge/>} <span className="similar-score">Relevance {Math.round(item.relevanceScore * 100)}%</span></summary>
          <p><b>Similarity:</b> {item.explanation ? cited(item.explanation) : 'Found by similar text only.'}</p>
          <p><b>Root cause then:</b> {item.rootCause ?? 'Not recorded'}</p>
          <p><b>Resolution then:</b> {item.resolution ?? 'Not recorded'}</p>
          <Link to={`/incidents/${item.id}`}>Open {item.ticketNumber}</Link>
        </details>)}
    </Section>

    <Section title={`Relevant Knowledge (${knowledge.length})`}>
      {knowledge.length === 0 ? <p className="incident-detail-empty">No document or problem record was used.</p>
        : <ul>{knowledge.map(source => <li key={source.number}><b>{source.title}</b> {cite([source.number])}
          <small>{sourceNames[source.type]}{source.pageNumber ? `, page ${source.pageNumber}` : ''}</small>
          {source.quotes.map((quote, index) => <blockquote key={index}>{quote}</blockquote>)}
        </li>)}</ul>}
    </Section>

    <Section title="AI Assessment">
      <p><b>Evidence:</b> {assessment.evidenceExplanation}</p>
      <p><b>Confidence:</b> {assessment.confidence.explanation}</p>
      <Suggestions title="Limitations" items={assessment.limitations}/>
      <Suggestions title="Additional information required (AI suggestion, no source)" items={assessment.additionalInformation}/>
    </Section>

    <details className="ai-section" open={sourcesOpen} onToggle={event => setSourcesOpen(event.currentTarget.open)}>
      <summary>Sources ({sources.length})</summary>
      <ol className="ai-sources">{sources.map(source => <li key={source.number} id={`ai-source-${source.number}`}>
        <b>{source.reference && source.type !== 'Document' ? `${source.reference}: ` : ''}{source.title}</b> {source.isDemoData && <DemoBadge/>}
        <small>{sourceNames[source.type]}{source.pageNumber ? `, page ${source.pageNumber}` : ''}{source.relevance ? ` · ${source.relevance} relevance` : ''}</small>
        {source.quotes.map((quote, index) => <blockquote key={index}>{quote}</blockquote>)}
      </li>)}</ol>
    </details>

    <p className="incident-detail-muted">Written {new Date(data.createdAtUtc).toLocaleString()} for {data.requestedBy} · {data.model}</p>
    <AiFeedback url={feedbackUrl} initial={data.myFeedback}/>
  </div>
}
