import { useEffect, useRef, useState } from 'react'
import { api } from '../api'

interface ChatMessage { id: number; role: 'user' | 'assistant'; text: string; author?: string | null; provider?: string | null; model?: string | null; createdAtUtc: string }

const examples = [
  'Why did this routing pick that machine?',
  'Which tool pass takes the longest, and how could we shorten it?',
  'How would you hold this part, and how many setups does it need?',
  'What drives the price, and what would make it cheaper?',
]

/** Ask the AI anything about one component. It answers from the part, routing, tools and rates; it cannot change the estimate. */
export function PartChat({ componentId, partNumber }: { componentId: number; partNumber: string }) {
  const [messages, setMessages] = useState<ChatMessage[]>([])
  const [question, setQuestion] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const end = useRef<HTMLDivElement>(null)

  useEffect(() => {
    let live = true
    api.get<ChatMessage[]>(`/components/${componentId}/chat`)
      .then(m => { if (live) setMessages(m) })
      .catch(e => { if (live) setError((e as Error).message) })
    return () => { live = false }
  }, [componentId])

  useEffect(() => { end.current?.scrollIntoView({ block: 'nearest' }) }, [messages, busy])

  async function ask(text: string) {
    const q = text.trim()
    if (!q || busy) return
    setBusy(true); setError(null)
    try {
      const added = await api.post<ChatMessage[]>(`/components/${componentId}/chat`, { text: q })
      setMessages(m => [...m, ...added]); setQuestion('')
    } catch (e) { setError((e as Error).message) }
    finally { setBusy(false) }
  }

  async function clear() {
    if (!window.confirm(`Clear the whole conversation about ${partNumber}?`)) return
    try { await api.del(`/components/${componentId}/chat`); setMessages([]) }
    catch (e) { setError((e as Error).message) }
  }

  return (
    <>
      <h2>Ask the AI about {partNumber}</h2>
      <div className="card">
        <p className="lead">Ask anything about this component: machine setup, tool selection, feeds and speeds, time, pricing, or how to make it cheaper or faster. The AI sees the features, the saved routing, your machines and rates, and the tool library. It explains and suggests; it does not change the estimate.</p>
        <div className="chat" aria-live="polite">
          {messages.length === 0 && !busy && <div className="row">
            {examples.map(x => <button key={x} onClick={() => ask(x)}>{x}</button>)}
          </div>}
          {messages.map(m => (
            <div key={m.id} className={`bubble ${m.role}`}>
              <div className="who">{m.role === 'user' ? (m.author ?? 'You') : `AI${m.model ? ` (${m.model})` : ''}`}</div>
              {m.text}
            </div>
          ))}
          {busy && <div className="bubble assistant"><div className="who">AI</div>Thinking...</div>}
          <div ref={end} />
        </div>
        {error && <div className="msg error" role="alert">{error}</div>}
        <form className="row" style={{ marginTop: 12, alignItems: 'flex-end' }} onSubmit={e => { e.preventDefault(); void ask(question) }}>
          <div style={{ flex: 1, minWidth: 280 }}>
            <label htmlFor="chat-question">Your question</label>
            <textarea id="chat-question" rows={2} maxLength={4000} value={question} disabled={busy}
              onChange={e => setQuestion(e.target.value)}
              onKeyDown={e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); void ask(question) } }} />
          </div>
          <button className="primary" type="submit" disabled={busy || !question.trim()}>Ask</button>
          {messages.length > 0 && <button type="button" onClick={clear} disabled={busy}>Clear conversation</button>}
        </form>
      </div>
    </>
  )
}
