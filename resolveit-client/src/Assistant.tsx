import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import axios from 'axios'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { History, Plus, Send, Trash2 } from 'lucide-react'
import { api } from './api'
import { AiFeedback, type FeedbackValue } from './AiFeedback'
import { DemoBadge } from './SimilarIncidents'
import './assistant.css'

type Source = {
  number: number
  type: 'Document' | 'Incident' | 'WorkNote' | 'Problem'
  sourceId: string
  title: string
  reference: string | null
  pageNumber: number | null
  relevance: string
  quotes: string[]
  isDemoData: boolean
}
type Answer = {
  answered: boolean
  sources: Source[]
  limitations: string[]
  confidence: { level: string; explanation: string }
  searchedFor: string | null
}
type Message = {
  id: string
  role: 'User' | 'Assistant'
  createdAtUtc: string
  isHidden: boolean
  text: string | null
  answer: Answer | null
  feedback: FeedbackValue | null
}
type Conversation = { id: string; title: string | null; updatedAtUtc: string; messages: Message[] }
type Summary = Omit<Conversation, 'messages'>
type Pending = { question: string; conversationId: string | undefined }

const url = '/api/ai/conversations'
const sourceNames: Record<Source['type'], string> = { Document: 'Document', Incident: 'Past incident', WorkNote: 'Work notes', Problem: 'Problem record' }
const hiddenTitle = 'Hidden conversation'

function errorText(error: unknown, fallback: string) {
  const message = axios.isAxiosError(error) && error.response?.data?.message
  return typeof message === 'string' ? message : fallback
}

/** All text is shown as plain text, because questions, sources and answers can contain anything. */
export function Assistant() {
  const { id } = useParams()
  const navigate = useNavigate()
  const [items, setItems] = useState<Summary[]>([])
  const [listState, setListState] = useState<'loading' | 'ready' | 'failed'>('loading')
  const [canUseWorkNotes, setCanUseWorkNotes] = useState(false)
  const [conversation, setConversation] = useState<Conversation | null>(null)
  const [question, setQuestion] = useState('')
  const [includeWorkNotes, setIncludeWorkNotes] = useState(false)
  const [pending, setPending] = useState<Pending | null>(null)
  const [error, setError] = useState('')
  const [historyOpen, setHistoryOpen] = useState(false)
  const openId = useRef(id)
  const end = useRef<HTMLDivElement>(null)
  const input = useRef<HTMLTextAreaElement>(null)
  // The previous conversation must not stay visible while another one loads.
  const current = conversation?.id === id ? conversation : null
  const pendingHere = pending !== null && pending.conversationId === id

  useEffect(() => {
    let active = true
    api.get<{ items: Summary[]; canUseWorkNotes: boolean }>(url).then(({ data }) => {
      if (!active) return
      setItems(data.items)
      setCanUseWorkNotes(data.canUseWorkNotes)
      setListState('ready')
    }).catch(() => { if (active) setListState('failed') })
    return () => { active = false }
  }, [])

  useEffect(() => {
    openId.current = id
    if (!id) return
    let active = true
    // Always loaded again, so the server can check the access to the sources each time.
    api.get<Conversation>(`${url}/${id}`).then(({ data }) => { if (active) setConversation(data) })
      .catch(requestError => {
        if (active) setError(axios.isAxiosError(requestError) && requestError.response?.status === 404
          ? 'This conversation does not exist or is not available to you.' : errorText(requestError, 'The conversation could not be loaded.'))
      })
    return () => { active = false }
  }, [id])

  useEffect(() => { end.current?.scrollIntoView({ block: 'nearest' }) }, [current?.messages.length, pendingHere])

  const open = (next?: string) => {
    setError('')
    setHistoryOpen(false)
    if (next !== id) setConversation(null)
    navigate(next ? `/assistant/${next}` : '/assistant')
    input.current?.focus()
  }

  const send = async (event?: FormEvent) => {
    event?.preventDefault()
    const text = question.trim()
    if (text.length < 3 || pending) return
    setPending({ question: text, conversationId: id })
    setQuestion('')
    setError('')
    try {
      const { data } = await api.post<Conversation>(id ? `${url}/${id}/messages` : url, { question: text, includeWorkNotes })
      setItems(list => [{ id: data.id, title: data.title, updatedAtUtc: data.updatedAtUtc }, ...list.filter(item => item.id !== data.id)])
      // The user may have opened another conversation while waiting.
      if (openId.current === id) {
        setConversation(data)
        if (!id) navigate(`/assistant/${data.id}`, { replace: true })
      }
    } catch (requestError) {
      if (openId.current === id) {
        setError(errorText(requestError, 'The question could not be answered. Try again.'))
        setQuestion(draft => draft || text)
      }
    } finally {
      setPending(null)
    }
  }

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key !== 'Enter' || event.shiftKey || event.nativeEvent.isComposing) return
    event.preventDefault()
    void send()
  }

  const remove = async (item: Summary) => {
    if (!window.confirm(`Delete "${item.title ?? hiddenTitle}"? This cannot be undone.`)) return
    try {
      await api.delete(`${url}/${item.id}`)
      setItems(list => list.filter(other => other.id !== item.id))
      if (openId.current === item.id) open()
    } catch (requestError) {
      setError(errorText(requestError, 'The conversation could not be deleted.'))
    }
  }

  return <section className="assistant">
    <div role="navigation" className={`assistant-history${historyOpen ? ' is-open' : ''}`} aria-label="Conversations">
      <button type="button" className="assistant-new" onClick={() => open()}><Plus size={14}/>New conversation</button>
      {listState === 'loading' && <p className="assistant-muted">Loading conversations…</p>}
      {listState === 'failed' && <p className="assistant-error" role="alert">Your conversations could not be loaded.</p>}
      {listState === 'ready' && items.length === 0 && <p className="assistant-muted">No conversations yet.</p>}
      <ul>{items.map(item => <li key={item.id} className={item.id === id ? 'is-active' : ''}>
        <button type="button" className="assistant-item" aria-current={item.id === id} onClick={() => open(item.id)}>
          <span>{item.title ?? hiddenTitle}</span><small>{new Date(item.updatedAtUtc).toLocaleDateString()}</small>
        </button>
        <button type="button" className="assistant-delete" aria-label={`Delete ${item.title ?? hiddenTitle}`} disabled={pending?.conversationId === item.id}
          onClick={() => void remove(item)}><Trash2 size={13}/></button>
      </li>)}</ul>
    </div>

    <div className="assistant-chat">
      <button type="button" className="assistant-toggle" aria-expanded={historyOpen} onClick={() => setHistoryOpen(value => !value)}><History size={14}/>Conversations</button>
      <div className="assistant-messages">
        {!id && !pendingHere && <div className="assistant-welcome">
          <h2>What do you want to know?</h2>
          <p>Answers come only from company knowledge you have access to, and show their sources.</p>
        </div>}
        {id && !current && !error && <p className="assistant-muted" role="status">Loading conversation…</p>}
        {current?.messages.map(message => message.isHidden
          ? message.role === 'Assistant' && <p key={message.id} className="assistant-hidden">This question and answer are hidden, because you no longer have access to one of the sources.</p>
          : message.role === 'User'
            ? <div key={message.id} className="assistant-question">{message.text}</div>
            : message.answer && <AnswerView key={message.id} text={message.text ?? ''} answer={message.answer} feedback={message.feedback}
              feedbackUrl={`${url}/${current.id}/messages/${message.id}/feedback`}/>)}
        {pendingHere && <>
          <div className="assistant-question">{pending.question}</div>
          <p className="assistant-progress" role="status"><span className="ai-spinner" aria-hidden="true"/>Searching the sources and checking the answer…</p>
        </>}
        <div ref={end}/>
      </div>
      {error && <p className="assistant-error" role="alert">{error}</p>}
      <form className="assistant-form" onSubmit={event => void send(event)}>
        <textarea ref={input} aria-label="Your question" placeholder="Ask a question…" rows={2} maxLength={1000} value={question}
          onChange={event => setQuestion(event.target.value)} onKeyDown={onKeyDown}/>
        <button type="submit" className="assistant-send" aria-label="Send" disabled={pending !== null || question.trim().length < 3}><Send size={16}/></button>
        <div className="assistant-options">
          {canUseWorkNotes && <label><input type="checkbox" checked={includeWorkNotes} onChange={event => setIncludeWorkNotes(event.target.checked)}/>Use redacted work notes</label>}
          <span>Written by AI. Check the sources before you act.</span>
        </div>
      </form>
    </div>
  </section>
}

function AnswerView({ text, answer, feedback, feedbackUrl }: { text: string; answer: Answer; feedback: FeedbackValue | null; feedbackUrl: string }) {
  const [open, setOpen] = useState<number[]>([])
  const list = useRef<HTMLUListElement>(null)
  const show = (number: number) => {
    setOpen(numbers => [...numbers.filter(item => item !== number), number])
    window.requestAnimationFrame(() => list.current?.querySelector(`[data-source="${number}"]`)?.scrollIntoView({ block: 'nearest' }))
  }
  // "[2]" becomes a button only when there is a source 2. Other text in brackets stays text.
  const parts = text.split(/(\[\d+\])/).map((part, index) => {
    const number = /^\[\d+\]$/.test(part) ? Number(part.slice(1, -1)) : 0
    return answer.sources.some(source => source.number === number)
      ? <button type="button" key={index} className="ai-cite" aria-label={`Show source ${number}`} onClick={() => show(number)}>{number}</button> : part
  })
  return <article className="assistant-answer">
    {answer.searchedFor && <p className="assistant-muted">Understood as: {answer.searchedFor}</p>}
    <p className="assistant-text">{parts}</p>
    {answer.sources.length > 0 && <>
      <h3>Sources</h3>
      <ul ref={list} className="assistant-sources">{answer.sources.map(source => <li key={source.number} data-source={source.number}>
        <details open={open.includes(source.number)} onToggle={event => {
          const isOpen = event.currentTarget.open
          setOpen(numbers => isOpen === numbers.includes(source.number) ? numbers : isOpen ? [...numbers, source.number] : numbers.filter(item => item !== source.number))
        }}>
          <summary>{source.number}. {source.type === 'Incident' && source.reference ? `${source.reference}: ` : ''}{source.title} {source.isDemoData && <DemoBadge/>}
            <small>{sourceNames[source.type]}{source.pageNumber ? `, page ${source.pageNumber}` : ''} · {source.relevance} relevance</small></summary>
          {source.quotes.map((quote, index) => <blockquote key={index}>{quote}</blockquote>)}
          {(source.type === 'Incident' || source.type === 'WorkNote') && <Link to={`/incidents/${source.sourceId}`}>Open incident</Link>}
        </details>
      </li>)}</ul>
    </>}
    <details className="assistant-about">
      <summary>{answer.answered ? `Confidence: ${answer.confidence.level}` : 'Why is there no answer?'}</summary>
      <p>{answer.confidence.explanation}</p>
      <ul>{answer.limitations.map((item, index) => <li key={index}>{item}</li>)}</ul>
    </details>
    <AiFeedback url={feedbackUrl} initial={feedback}/>
  </article>
}
