import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, type JobSummary } from '../api'

export default function Jobs({ canEdit }: { canEdit: boolean }) {
  const [jobs, setJobs] = useState<JobSummary[]>([])
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const navigate = useNavigate()
  useEffect(() => { api.get<JobSummary[]>('/jobs').then(setJobs).catch(e => setError(e.message)) }, [])

  async function create(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      const form = new FormData(e.currentTarget)
      for (const key of ['model', 'print']) { const f = form.get(key); if (f instanceof File && f.size === 0) form.delete(key) }
      form.set('controlledData', String(form.get('controlledData') === 'on'))
      const r = await api.upload<{ id: number }>('/jobs', form)
      navigate(`/jobs/${r.id}`)
    } catch (err) { setError((err as Error).message) } finally { setBusy(false) }
  }

  return (
    <>
      <h1>Jobs</h1>
      <p className="lead">Upload a solid model, a print, or both. An assembly is split into components that are quoted one by one.</p>
      {error && <div className="msg error" role="alert">{error}</div>}
      {canEdit && (
        <form className="card" onSubmit={create}>
          <h2 style={{ marginTop: 0 }}>New job</h2>
          <div className="grid">
            <div><label htmlFor="name">Job name</label><input id="name" name="name" required /></div>
            <div><label htmlFor="customer">Customer</label><input id="customer" name="customer" /></div>
            <div><label htmlFor="quantity">Quantity (assemblies or parts)</label><input id="quantity" name="quantity" type="number" min="1" defaultValue="1" required /></div>
            <div><label htmlFor="model">Solid model (.step, .stp)</label><input id="model" name="model" type="file" accept=".step,.stp" /></div>
            <div><label htmlFor="print">Print (PDF, PNG, JPG)</label><input id="print" name="print" type="file" accept=".pdf,.png,.jpg,.jpeg" /></div>
          </div>
          <div className="row" style={{ marginTop: 12 }}>
            <label className="check"><input type="checkbox" name="controlledData" />Controlled data (ITAR or CUI): only approved AI providers may see it</label>
          </div>
          <div className="row" style={{ marginTop: 12 }}><button className="primary" disabled={busy}>{busy ? 'Uploading' : 'Create job'}</button></div>
        </form>
      )}
      <table>
        <thead><tr><th>Job</th><th>Customer</th><th className="num">Quantity</th><th className="num">Components</th><th>Created</th><th></th></tr></thead>
        <tbody>
          {jobs.length === 0 && <tr><td colSpan={6}>No jobs yet.</td></tr>}
          {jobs.map(j => (
            <tr key={j.id}>
              <td className="key"><Link to={`/jobs/${j.id}`}>{j.name}</Link></td><td>{j.customer}</td>
              <td className="num">{j.quantity}</td><td className="num">{j.components}</td>
              <td>{new Date(j.createdAtUtc + 'Z').toLocaleString()}</td>
              <td>{j.controlledData && <span className="tag dummy">Controlled</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  )
}
