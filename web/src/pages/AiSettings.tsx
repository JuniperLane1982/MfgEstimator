import { useEffect, useState } from 'react'
import { api, type AiSetting, type AiSettingsResponse } from '../api'

const stepLabels: Record<string, { title: string; help: string }> = {
  PlanDrafter: { title: 'Plan drafter', help: 'Who drafts the manufacturing plan: a model, or Human only.' },
  PrintReader: { title: 'Print reader', help: 'Vision model that reads 2D prints and GD&T.' },
  Chat: { title: 'Part chat', help: 'Model that answers questions about a part, plan or quote.' },
  Embedding: { title: 'Embedding model', help: 'Used for similar-job search. Changing it means re-embedding stored parts.' },
  FallbackDrafter: { title: 'Fallback drafter', help: 'Used when the plan drafter times out or errors.' },
}

export default function AiSettings() {
  const [data, setData] = useState<AiSettingsResponse | null>(null)
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)
  const load = () => api.get<AiSettingsResponse>('/admin/ai-settings').then(setData).catch(e => setMsg({ kind: 'error', text: e.message }))
  useEffect(() => { load() }, [])

  const update = (s: AiSetting, patch: Partial<AiSetting>) =>
    setData(d => d && { ...d, settings: d.settings.map(x => (x.id === s.id ? { ...x, ...patch } : x)) })

  async function save(s: AiSetting) {
    try {
      await api.put(`/admin/ai-settings/${s.step}`, s)
      setMsg({ kind: 'ok', text: `${stepLabels[s.step]?.title ?? s.step} saved. It applies to the next request.` })
      await load()
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  if (!data) return <>{msg && <div className={`msg ${msg.kind}`}>{msg.text}</div>}</>
  return (
    <>
      <h1>AI settings</h1>
      <p className="lead">Choose which provider and model handles each step. Providers and their credentials are set up on the server; this page only chooses among them.</p>
      {msg && <div className={`msg ${msg.kind}`} role="status">{msg.text}</div>}
      {data.settings.map(s => {
        const provider = data.providers.find(p => p.key === s.provider)
        const human = s.provider === data.humanOnly
        return (
          <div className="card" key={s.id}>
            <h2 style={{ marginTop: 0 }}>{stepLabels[s.step]?.title ?? s.step}</h2>
            <p className="lead">{stepLabels[s.step]?.help}</p>
            <div className="grid">
              <div><label htmlFor={`p-${s.id}`}>Provider</label>
                <select id={`p-${s.id}`} value={s.provider} onChange={e => update(s, { provider: e.target.value, model: '' })}>
                  <option value={data.humanOnly}>{s.step === 'PlanDrafter' ? 'Human only' : 'Not set'}</option>
                  {data.providers.map(p => <option key={p.key} value={p.key}>{p.key}</option>)}
                </select></div>
              <div><label htmlFor={`m-${s.id}`}>Model ID</label>
                <input id={`m-${s.id}`} list={`models-${s.id}`} disabled={human} value={s.model ?? ''}
                  placeholder={human ? '' : 'Model ID from the provider'} onChange={e => update(s, { model: e.target.value })} />
                <datalist id={`models-${s.id}`}>{provider?.models.map(m => <option key={m} value={m} />)}</datalist></div>
              <div><label htmlFor={`t-${s.id}`}>Temperature</label>
                <input id={`t-${s.id}`} type="number" step="0.1" min="0" max="2" disabled={human} value={s.temperature}
                  onChange={e => update(s, { temperature: Number(e.target.value) })} /></div>
            </div>
            <div className="row" style={{ marginTop: 12 }}>
              <button className="primary" onClick={() => save(s)}>Save</button>
              {provider && <span className="tag">{provider.approvedForControlledData ? 'Approved for controlled data' : 'Not approved for controlled data'}</span>}
              {s.changedBy && <span>Last changed by {s.changedBy} on {new Date(s.changedAtUtc).toLocaleString()}</span>}
            </div>
          </div>
        )
      })}
    </>
  )
}
