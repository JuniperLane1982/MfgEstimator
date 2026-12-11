import { useState } from 'react'
import { api, type Estimate, type EstimatePrice } from '../api'

type Run = <T>(action: () => Promise<T>, done: string | ((result: T) => string)) => Promise<void>
const text = (v?: number | null) => (v == null ? '' : String(v))
const num = (v: string) => (v.trim() === '' ? null : Number(v))

/** Shop-floor times for a finished job. These feed the learned correction factors. */
export function Actuals({ estimate, price, run }: { estimate: Estimate; price: EstimatePrice | null; run: Run }) {
  const [setup, setSetup] = useState<Record<number, string>>(() =>
    Object.fromEntries(estimate.operations.map(o => [o.id!, text(o.actualSetupMinutes)])))
  const [pass, setPass] = useState<Record<number, string>>(() =>
    Object.fromEntries(estimate.operations.flatMap(o => o.toolPasses.map(p => [p.id!, text(p.actualMinutes)]))))
  const [quantity, setQuantity] = useState(text(estimate.actualQuantity ?? estimate.quantity))
  const [note, setNote] = useState(estimate.actualsNote ?? '')

  const save = () => run(() => api.put(`/estimates/${estimate.id}/actuals`, {
    quantity: num(quantity), note,
    operations: estimate.operations.map(o => ({
      operationId: o.id, actualSetupMinutes: num(setup[o.id!] ?? ''),
      toolPasses: o.toolPasses.map(p => ({ toolPassId: p.id, actualMinutes: num(pass[p.id!] ?? '') })),
    })),
  }), 'Actual times saved. They now count toward the learned times.')

  return (
    <>
      <h2>Actual times from the shop floor</h2>
      <div className="card">
        <p className="lead">After the job runs, enter what it really took. Leave a box empty when you have no measurement for it.
          {estimate.actualsRecordedAtUtc
            ? ` Last saved ${new Date(estimate.actualsRecordedAtUtc).toLocaleDateString()}${estimate.actualsRecordedBy ? ` by ${estimate.actualsRecordedBy}` : ''}.`
            : ' Saving actuals locks this routing version.'}</p>
        <table>
          <thead><tr><th>Op</th><th>Machine</th><th>Tool</th><th>Operation</th><th className="num">Planned</th><th>Actual</th><th className="num">Difference</th></tr></thead>
          <tbody>
            {estimate.operations.map((o, i) => {
              const priced = price?.operations[i]
              return [
                <tr key={`o${o.id}`}>
                  <td className="key">{(i + 1) * 10}</td><td>{o.machineCode}</td><td colSpan={2}>Setup (minutes)</td>
                  <td className="num">{o.setupMinutes.toFixed(0)}</td>
                  <td><input aria-label={`Actual setup minutes, op ${(i + 1) * 10}`} type="number" min="0" step="any" style={{ width: 100 }} value={setup[o.id!] ?? ''} onChange={e => setSetup(s => ({ ...s, [o.id!]: e.target.value }))} /></td>
                  <td className="num">{diff(o.setupMinutes, num(setup[o.id!] ?? ''))}</td>
                </tr>,
                ...o.toolPasses.map((p, k) => {
                  const planned = priced?.toolPasses[k]?.minutes
                  return (
                    <tr key={`p${p.id}`}>
                      <td></td><td></td><td>{p.toolCode}</td><td>{p.operationType}, {p.featureType} (minutes per part)</td>
                      <td className="num">{planned?.toFixed(2)}</td>
                      <td><input aria-label={`Actual minutes per part, ${p.toolCode} ${p.operationType}`} type="number" min="0" step="any" style={{ width: 100 }} value={pass[p.id!] ?? ''} onChange={e => setPass(s => ({ ...s, [p.id!]: e.target.value }))} /></td>
                      <td className="num">{diff(planned, num(pass[p.id!] ?? ''))}</td>
                    </tr>
                  )
                }),
              ]
            })}
          </tbody>
        </table>
        <div className="row" style={{ marginTop: 12, alignItems: 'flex-end' }}>
          <div><label htmlFor="actual-qty">Quantity made</label><input id="actual-qty" type="number" min="1" style={{ width: 120 }} value={quantity} onChange={e => setQuantity(e.target.value)} /></div>
          <div style={{ flex: 1, minWidth: 260 }}><label htmlFor="actual-note">Note for next time (optional)</label><input id="actual-note" value={note} maxLength={400} onChange={e => setNote(e.target.value)} /></div>
          <button className="primary" onClick={save}>Save actual times</button>
        </div>
      </div>
    </>
  )
}

function diff(planned?: number | null, actual?: number | null) {
  if (!planned || actual == null || actual <= 0) return ''
  const pct = ((actual - planned) / planned) * 100
  return `${pct >= 0 ? '+' : ''}${pct.toFixed(0)}%`
}
