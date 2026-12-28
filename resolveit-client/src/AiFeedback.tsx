import { useState } from 'react'
import axios from 'axios'
import { ThumbsDown, ThumbsUp } from 'lucide-react'
import { api } from './api'
import './ai-feedback.css'

export type FeedbackType = 'Helpful' | 'Unhelpful' | 'IncorrectAnswer' | 'MissingInformation' | 'IncorrectCitation'
export type FeedbackValue = { feedbackType: FeedbackType; comments: string | null }

const reasons: [FeedbackType, string][] = [
  ['Unhelpful', 'Not helpful'], ['IncorrectAnswer', 'Incorrect answer'], ['MissingInformation', 'Missing information'], ['IncorrectCitation', 'Incorrect citation'],
]

/** Rates one AI answer or report. A click saves at once; the reason and the comment are optional. */
export function AiFeedback({ url, initial }: { url: string; initial: FeedbackValue | null }) {
  const [type, setType] = useState(initial?.feedbackType ?? null)
  const [comments, setComments] = useState(initial?.comments ?? '')
  const [open, setOpen] = useState(false)
  const [state, setState] = useState<'' | 'saving' | 'saved'>('')
  const [error, setError] = useState('')

  const save = async (value: FeedbackType, keepOpen: boolean) => {
    const before = type
    setType(value)
    setState('saving')
    setError('')
    if (keepOpen) setOpen(true)
    try {
      await api.put(url, { feedbackType: value, comments })
      setState('saved')
      setOpen(keepOpen)
    } catch (requestError) {
      const message = axios.isAxiosError(requestError) && requestError.response?.data?.message
      setType(before)
      setState('')
      setError(typeof message === 'string' ? message : 'The feedback could not be saved.')
    }
  }

  const negative = type !== null && type !== 'Helpful'
  return <form className="ai-opinion" onSubmit={event => { event.preventDefault(); if (type) void save(type, false) }}>
    <button type="button" aria-label="Helpful" aria-pressed={type === 'Helpful'} disabled={state === 'saving'} onClick={() => void save('Helpful', true)}><ThumbsUp size={13}/></button>
    <button type="button" aria-label="Not helpful" aria-pressed={negative} disabled={state === 'saving'} onClick={() => void save(negative ? type : 'Unhelpful', true)}><ThumbsDown size={13}/></button>
    {state === 'saved' && <span role="status">Feedback saved.</span>}
    {error && <span className="ai-opinion-error" role="alert">{error}</span>}
    {open && <div className="ai-opinion-more">
      {negative && <div role="group" aria-label="What was wrong?">{reasons.map(([value, label]) =>
        <button type="button" key={value} aria-pressed={type === value} disabled={state === 'saving'} onClick={() => void save(value, true)}>{label}</button>)}</div>}
      <input aria-label="Feedback comment" placeholder="What was right or wrong? (optional)" maxLength={2000} value={comments} onChange={event => setComments(event.target.value)}/>
      <button type="submit" disabled={state === 'saving'}>Save comment</button>
      <small>Administrators can read your comment, without your name.</small>
    </div>}
  </form>
}
