import { useEffect, useState } from 'react'
import { api } from '../api'

export default function Access() {
  const [settings, setSettings] = useState<Record<string, string> | null>(null)
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)
  useEffect(() => { api.get<Record<string, string>>('/admin/app-settings').then(setSettings).catch(e => setMsg({ kind: 'error', text: e.message })) }, [])

  async function set(key: string, value: string, done: string) {
    try {
      await api.put(`/admin/app-settings/${key}`, { value })
      setSettings(s => s && { ...s, [key]: value })
      setMsg({ kind: 'ok', text: done })
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  if (!settings) return <>{msg && <div className={`msg ${msg.kind}`}>{msg.text}</div>}</>
  const customerOn = settings.CustomerAccessEnabled === 'true'
  return (
    <>
      <h1>Access and integrations</h1>
      <p className="lead">Staff roles come from Active Directory groups. These switches control customer sign-in and outside systems.</p>
      {msg && <div className={`msg ${msg.kind}`} role="status">{msg.text}</div>}

      <div className="card">
        <h2 style={{ marginTop: 0 }}>Customer access</h2>
        <p className="lead">When off, customer accounts cannot use the site. Staff are not affected.</p>
        <label className="check">
          <input type="checkbox" checked={customerOn}
            onChange={e => set('CustomerAccessEnabled', String(e.target.checked), `Customer access turned ${e.target.checked ? 'on' : 'off'}.`)} />
          Customer access is {customerOn ? 'on' : 'off'}
        </label>
      </div>

      <div className="card">
        <h2 style={{ marginTop: 0 }}>Integrations</h2>
        <table>
          <thead><tr><th>System</th><th>Purpose</th><th>Status</th></tr></thead>
          <tbody>
            <tr><td className="key">Tool library</td><td>Use your real tool and cutting-data database</td><td><span className="tag dummy">Built-in placeholder library in use</span> <button disabled>Connect (not built yet)</button></td></tr>
            <tr><td className="key">Infor SyteLine 10</td><td>Past jobs in, quotes out</td><td><button disabled>Connect (not built yet)</button></td></tr>
          </tbody>
        </table>
      </div>
    </>
  )
}
