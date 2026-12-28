import { useState } from 'react'
import axios from 'axios'
import { Link } from 'react-router-dom'
import { api } from './api'

type SimilarIncident = {
  id: string
  ticketNumber: string
  title: string
  category: string
  application: string | null
  teamName: string | null
  rootCause: string | null
  resolution: string | null
  resolvedAtUtc: string | null
  relevanceScore: number
  isDemoData: boolean
}

export function DemoBadge() {
  return <span className="demo-badge" title="Invented for demonstrations. Not a real incident.">Demo data</span>
}

/** Searches only when asked, because every search is a paid request. The server decides which incidents are returned. */
export function SimilarIncidents({ incidentId }: { incidentId: string }) {
  const [items, setItems] = useState<SimilarIncident[] | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)

  const search = async () => {
    setLoading(true)
    setError('')
    try {
      const { data } = await api.get<{ items: SimilarIncident[]; note: string }>(`/api/incidents/${incidentId}/similar`)
      setItems(data.items)
      setNote(data.note)
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setError(typeof message === 'string' ? message : 'Similar incidents could not be loaded.')
    } finally {
      setLoading(false)
    }
  }

  return <section className="incident-detail-card similar-incidents">
    <div className="incident-card-heading">
      <h2>Similar Past Incidents</h2>
      <button type="button" className="similar-search" disabled={loading} onClick={() => void search()}>{loading ? 'Searching…' : items ? 'Search Again' : 'Find Similar'}</button>
    </div>
    {error && <p className="incident-detail-error" role="alert">{error}</p>}
    {!items && !error && <p className="incident-detail-empty">Search resolved incidents you have access to.</p>}
    {items?.length === 0 && <p className="incident-detail-empty">No similar incidents found.</p>}
    {items && items.length > 0 && <ul>{items.map(item => <li key={item.id}>
      <div className="similar-title">
        <Link to={`/incidents/${item.id}`}>{item.ticketNumber}</Link>
        <strong>{item.title}</strong>
        {item.isDemoData && <DemoBadge/>}
        <span className="similar-score">Relevance {Math.round(item.relevanceScore * 100)}%</span>
      </div>
      <p><b>Root cause:</b> {item.rootCause ?? 'Not recorded'}</p>
      <p><b>Resolution:</b> {item.resolution ?? 'Not recorded'}</p>
    </li>)}</ul>}
    {items && note && <p className="incident-detail-muted">{note}</p>}
  </section>
}
