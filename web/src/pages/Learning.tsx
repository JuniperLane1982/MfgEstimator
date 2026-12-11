import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../api'

interface Summary { estimates: number; estimatedMinutes: number; actualMinutes: number; meanAbsoluteErrorPercent?: number | null; biasPercent?: number | null }
interface Factor { scope: string; toolCode?: string | null; material?: string | null; operationType: string; featureType?: string | null; factor: number; samples: number; lowestRatio: number; highestRatio: number; inUse: boolean }
interface FinishedJob {
  estimateId: number; job: string; partNumber: string; material: string; version: number; quantity: number
  recordedAtUtc: string; recordedBy?: string | null; note?: string | null; toolPassesMeasured: number
  estimatedRunMinutes: number; actualRunMinutes: number; estimatedSetupMinutes: number; actualSetupMinutes: number
}
interface LearningData { minSamples: number; minFactor: number; maxFactor: number; run: Summary; setup: Summary; factors: Factor[]; jobs: FinishedJob[] }

const pct = (v?: number | null) => (v == null ? 'No data yet' : `${v > 0 ? '+' : ''}${v.toFixed(1)}%`)

export default function Learning() {
  const [data, setData] = useState<LearningData | null>(null)
  const [error, setError] = useState('')
  useEffect(() => { api.get<LearningData>('/learning').then(setData).catch(e => setError((e as Error).message)) }, [])

  if (error) return <div className="msg error" role="alert">{error}</div>
  if (!data) return <p>Loading...</p>
  return (
    <>
      <h1>Learning</h1>
      <p className="lead">What finished jobs have taught the estimator. Each time actual times are saved on a job, the learned factors below update. New routings start with these factors, and "Apply learned times" on a job brings an existing routing up to date.</p>

      <div className="card">
        <div className="grid">
          <div><label>Finished estimates with actual times</label><strong>{data.jobs.length}</strong></div>
          <div><label>Run time: average miss per job</label><strong>{data.run.meanAbsoluteErrorPercent == null ? 'No data yet' : `${data.run.meanAbsoluteErrorPercent.toFixed(1)}%`}</strong></div>
          <div><label>Run time: quoted vs actual overall</label><strong>{pct(data.run.biasPercent)}</strong></div>
          <div><label>Setup time: quoted vs actual overall</label><strong>{pct(data.setup.biasPercent)}</strong></div>
        </div>
        <p className="lead" style={{ marginTop: 12 }}>A negative percentage means jobs were quoted short of what they really took.</p>
      </div>

      <h2>Learned factors</h2>
      <p className="lead">A factor is the middle value of actual time divided by calculated time for similar tool passes. It is used once it has {data.minSamples} or more measurements, and the most specific match wins. Factors are kept between {data.minFactor} and {data.maxFactor}.</p>
      <table>
        <thead><tr><th>Applies to</th><th>Tool</th><th>Material</th><th>Operation</th><th>Feature type</th><th className="num">Factor</th><th className="num">Measurements</th><th className="num">Range seen</th><th>Status</th></tr></thead>
        <tbody>
          {data.factors.length === 0 && <tr><td colSpan={9}>Nothing learned yet. Approve an estimate, run the job, then save its actual times on the job page.</td></tr>}
          {data.factors.map((f, i) => (
            <tr key={i}>
              <td>{f.scope}</td><td>{f.toolCode ?? 'Any'}</td><td>{f.material ?? 'Any'}</td><td>{f.operationType}</td><td>{f.featureType ?? 'Any'}</td>
              <td className="num"><strong>{f.factor.toFixed(2)}</strong></td><td className="num">{f.samples}</td>
              <td className="num">{f.lowestRatio.toFixed(2)} to {f.highestRatio.toFixed(2)}</td>
              <td>{f.inUse ? 'In use' : <span className="tag dummy">Needs {data.minSamples - f.samples} more</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <h2>Finished jobs</h2>
      <table>
        <thead><tr><th>Job</th><th>Part</th><th>Material</th><th className="num">Qty</th><th className="num">Run min per part: quoted</th><th className="num">Actual</th><th className="num">Setup min: quoted</th><th className="num">Actual</th><th>Recorded</th><th>Note</th></tr></thead>
        <tbody>
          {data.jobs.length === 0 && <tr><td colSpan={10}>No finished jobs yet.</td></tr>}
          {data.jobs.map(j => (
            <tr key={j.estimateId}>
              <td className="key">{j.job}</td><td>{j.partNumber} (v{j.version})</td><td>{j.material}</td><td className="num">{j.quantity}</td>
              <td className="num">{j.toolPassesMeasured ? j.estimatedRunMinutes.toFixed(2) : ''}</td><td className="num">{j.toolPassesMeasured ? j.actualRunMinutes.toFixed(2) : ''}</td>
              <td className="num">{j.estimatedSetupMinutes.toFixed(0)}</td><td className="num">{j.actualSetupMinutes.toFixed(0)}</td>
              <td>{new Date(j.recordedAtUtc).toLocaleDateString()}{j.recordedBy ? `, ${j.recordedBy}` : ''}</td>
              <td style={{ whiteSpace: 'normal' }}>{j.note}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="lead" style={{ marginTop: 12 }}>Open a job from <Link to="/jobs">Jobs</Link> to enter its actual times.</p>
    </>
  )
}
