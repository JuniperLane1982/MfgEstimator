import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, money, type SimilarJobs as SimilarJobsResult } from '../api'

const percent = (v: number) => `${Math.round(v * 100)}%`

/** Earlier parts like this one, with what they were quoted at and how they really ran. */
export function SimilarJobs({ componentId }: { componentId: number }) {
  const [data, setData] = useState<SimilarJobsResult | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let current = true
    api.get<SimilarJobsResult>(`/components/${componentId}/similar`)
      .then(d => { if (current) { setData(d); setError('') } })
      .catch(e => { if (current) setError(e.message) })
    return () => { current = false }
  }, [componentId])

  return (
    <>
      <h2>Similar earlier parts</h2>
      <div className="card">
        {error && <div className="msg error">{error}</div>}
        {!data && !error && <p className="lead">Looking for similar parts.</p>}
        {data && <>
          <p className="lead">
            {data.compared === 0
              ? 'There are no approved or finished estimates to compare against yet.'
              : `Compared against ${data.compared} earlier ${data.compared === 1 ? 'part' : 'parts'} that have an approved estimate or actual times. Compared on: ${data.method.toLowerCase()}.`}
          </p>
          {data.warning && <div className="msg warn">{data.warning}</div>}
          {data.compared > 0 && data.jobs.length === 0 && <p className="lead">None of them are close enough to be a useful comparison.</p>}
          {data.jobs.length > 0 && <table>
            <thead><tr>
              <th>Match</th><th>Part</th><th>Job</th><th>Why</th><th className="num">Qty</th>
              <th className="num">Run min per part</th><th className="num">Setup min</th><th className="num">Unit price</th><th>How it ran</th>
            </tr></thead>
            <tbody>
              {data.jobs.map(j => (
                <tr key={j.componentId}>
                  <td className="key">{percent(j.score)}</td>
                  <td>{j.partNumber}<div className="flag" style={{ color: 'inherit' }}>{[j.material, j.shape].filter(Boolean).join(', ')}</div></td>
                  <td><Link to={`/jobs/${j.jobId}`}>{j.job}</Link></td>
                  <td><div className="flag" style={{ color: 'inherit', maxWidth: 320 }}>{j.reasons.join('. ') || 'Little in common'}</div></td>
                  <td className="num">{j.quantity}</td>
                  <td className="num">{j.runMinutesPerPart.toFixed(2)}</td>
                  <td className="num">{j.setupMinutes.toFixed(0)}</td>
                  <td className="num">{j.fullyPriced ? money(j.unitPrice) : 'Not fully priced'}</td>
                  <td>
                    {j.hasActuals
                      ? (j.actualOverPlanned == null ? 'Made' : `Made: took ${percent(j.actualOverPlanned)} of the planned time`)
                      : 'Quoted, not made yet'}
                    {j.note && <div className="flag" style={{ color: 'inherit' }}>{j.note}</div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>}
        </>}
      </div>
    </>
  )
}
