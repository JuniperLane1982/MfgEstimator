import { useCallback, useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { PartChat } from './PartChat'
import { Actuals } from './Actuals'
import { SimilarJobs } from './SimilarJobs'
import { api, money, type CuttingRow, type Estimate, type EstimatePrice, type Feature, type JobComponent, type JobDetail, type MachineRow, type Operation, type Tool, type ToolPass } from '../api'

const featureTypes = ['Hole', 'Bore', 'Thread', 'Pocket floor', 'Pocket wall', 'Slot', 'Face', 'Outside profile', 'Outside diameter', 'Chamfer', '3D surface']
const passFeatureTypes = ['Any', ...featureTypes]
const operationTypes = ['Roughing', 'Semi-finishing', 'Finishing', 'Drilling', 'Spot drilling', 'Reaming', 'Tapping', 'Thread milling', 'Chamfering']
const holeOps = ['Drilling', 'Spot drilling', 'Reaming', 'Tapping']
const num = (v: string) => (v === '' ? null : Number(v))
type PrintMatch = { added: number; matched: number; conflicts: number; printOnly: number; modelOnly: number }

function printSummary(m: PrintMatch) {
  const parts = [`${m.matched} print callout${m.matched === 1 ? '' : 's'} matched to model features`]
  if (m.conflicts) parts.push(`${m.conflicts} where the print and model disagree`)
  if (m.printOnly) parts.push(`${m.printOnly} on the print but not found in the model`)
  if (m.modelOnly) parts.push(`${m.modelOnly} in the model with no print callout`)
  if (m.added - m.printOnly > 0) parts.push(`${m.added - m.printOnly} other print feature${m.added - m.printOnly === 1 ? '' : 's'} added`)
  return `Print read: ${parts.join(', ')}. Check each row marked Review, then confirm it.`
}

type Msg = { kind: 'ok' | 'error' | 'warn'; text: string } | null

export default function JobDetailPage({ canEdit }: { canEdit: boolean }) {
  const { id } = useParams()
  const [data, setData] = useState<JobDetail | null>(null)
  const [selected, setSelected] = useState<number | null>(null)
  const [machines, setMachines] = useState<MachineRow[]>([])
  const [tools, setTools] = useState<Tool[]>([])
  const [materials, setMaterials] = useState<string[]>([])
  const [msg, setMsg] = useState<Msg>(null)

  const load = useCallback(async () => {
    try {
      const d = await api.get<JobDetail>(`/jobs/${id}`)
      setData(d)
      setSelected(s => s ?? d.components[0]?.component.id ?? null)
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }, [id])
  useEffect(() => {
    load()
    api.get<MachineRow[]>('/machines').then(setMachines).catch(() => {})
    api.get<{ tools: Tool[] }>('/tools').then(r => setTools(r.tools)).catch(() => {})
    api.get<CuttingRow[]>('/cutting-data').then(r => setMaterials([...new Set(r.map(x => x.data.material))].sort())).catch(() => {})
  }, [load])

  async function run<T>(action: () => Promise<T>, done: string | ((result: T) => string)) {
    try { const result = await action(); setMsg({ kind: 'ok', text: typeof done === 'string' ? done : done(result) }); await load() }
    catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  if (!data) return <>{msg && <div className={`msg ${msg.kind}`}>{msg.text}</div>}</>
  const current = data.components.find(c => c.component.id === selected)

  function setInclusion(c: JobComponent, include: boolean) {
    let reason = c.exclusionReason ?? ''
    let sourcing = c.sourcing
    if (!include) {
      reason = window.prompt(`Why exclude ${c.part.partNumber} from the quote? (for example: purchased, customer supplies, outsource, no-quote)`, reason) ?? ''
      if (!reason.trim()) return
    } else sourcing = 'Make'
    run(() => api.put(`/components/${c.id}`, { quantityPerAssembly: c.quantityPerAssembly, sourcing, includedInQuote: include, exclusionReason: reason }),
      include ? `${c.part.partNumber} is back in the quote.` : `${c.part.partNumber} excluded from the quote.`)
  }

  return (
    <>
      <p><Link to="/jobs">All jobs</Link></p>
      <h1>{data.job.name}</h1>
      <p className="lead">{data.job.customer ? `${data.job.customer}, ` : ''}quantity {data.job.quantity}{data.job.controlledData ? ', controlled data' : ''}</p>
      {msg && <div className={`msg ${msg.kind}`} role="status">{msg.text}</div>}

      <h2>Components</h2>
      <table>
        <thead><tr><th>In quote</th><th>Component</th><th className="num">Qty per assy</th><th className="num">Order qty</th><th>Status</th>
          <th className="num">Min per part</th><th className="num">Unit price</th><th className="num">Price</th><th></th></tr></thead>
        <tbody>
          {data.components.map(({ component: c, estimate, price }) => (
            <tr key={c.id}>
              <td><input type="checkbox" aria-label={`Include ${c.part.partNumber} in quote`} disabled={!canEdit} checked={c.includedInQuote} onChange={e => setInclusion(c, e.target.checked)} /></td>
              <td className="key">{c.part.partNumber}</td>
              <td className="num">{c.quantityPerAssembly}</td><td className="num">{c.quantityPerAssembly * data.job.quantity}</td>
              <td>{!c.includedInQuote ? `Excluded: ${c.exclusionReason}` : !estimate ? 'No routing yet' : !price?.complete ? 'Routing incomplete' : estimate.approved ? 'Approved' : 'Priced, not approved'}</td>
              <td className="num">{c.includedInQuote && price ? price.runMinutesPerPart.toFixed(2) : ''}</td>
              <td className="num">{c.includedInQuote && price?.complete ? money(price.unitPrice) : ''}</td>
              <td className="num">{c.includedInQuote && price?.complete ? money(price.price) : ''}</td>
              <td><button onClick={() => setSelected(c.id)} disabled={selected === c.id}>{selected === c.id ? 'Open below' : 'Open'}</button></td>
            </tr>
          ))}
        </tbody>
        <tfoot><tr>
          <td colSpan={7}><strong>Quote total</strong> ({data.quote.includedComponents} included, {data.quote.excludedComponents} excluded{data.quote.unpriced > 0 ? `, ${data.quote.unpriced} not fully priced` : ''}; {data.quote.totalHours.toFixed(2)} machine hours{data.quote.minimumAdjustment > 0 ? `; includes ${money(data.quote.minimumAdjustment)} to reach the minimum order charge` : ''})</td>
          <td className="num"><strong>{money(data.quote.totalPrice)}</strong></td><td></td>
        </tr></tfoot>
      </table>

      {canEdit && <div className="row" style={{ marginTop: 12 }}>
        <button className="primary" onClick={() => api.download(`/jobs/${id}/quote/pdf`, 'quote.pdf').then(() => setMsg({ kind: 'ok', text: 'Quote PDF downloaded.' })).catch(e => setMsg({ kind: 'error', text: e.message }))}>Download quote PDF</button>
        <button onClick={() => api.download(`/jobs/${id}/quote/xlsx`, 'quote.xlsx').then(() => setMsg({ kind: 'ok', text: 'Quote workbook downloaded.' })).catch(e => setMsg({ kind: 'error', text: e.message }))}>Download Excel breakdown</button>
        <span>The PDF is for the customer and shows prices only. The Excel file has the full cost and time breakdown.</span>
      </div>}

      {current && <ComponentPanel key={`${current.component.id}-${current.estimate?.id ?? 0}-${current.component.part.features.length}`} component={current.component} estimate={current.estimate} price={current.price}
        machines={machines} tools={tools} materials={materials} canEdit={canEdit} run={run} />}
    </>
  )
}

function ComponentPanel({ component, estimate, price, machines, tools, materials, canEdit, run }: {
  component: JobComponent; estimate: Estimate | null; price: EstimatePrice | null; machines: MachineRow[]; tools: Tool[]; materials: string[]
  canEdit: boolean; run: <T>(action: () => Promise<T>, done: string | ((result: T) => string)) => Promise<void>
}) {
  const [part, setPart] = useState(component.part)
  const [features, setFeatures] = useState<Feature[]>(component.part.features)
  const [ops, setOps] = useState<Operation[]>(estimate?.operations ?? [])

  const setFeature = (i: number, patch: Partial<Feature>) => setFeatures(fs => fs.map((f, j) => (j === i ? { ...f, ...patch } : f)))
  const setOp = (i: number, patch: Partial<Operation>) => setOps(os => os.map((o, j) => (j === i ? { ...o, ...patch } : o)))
  const setPass = (i: number, k: number, patch: Partial<ToolPass>) =>
    setOp(i, { toolPasses: ops[i].toolPasses.map((p, j) => (j === k ? { ...p, ...patch } : p)) })
  const newPass = (): ToolPass => ({ toolCode: tools[0]?.code ?? '', operationType: 'Roughing', featureType: 'Any', holeCount: 0, calibrationFactor: 1 })
  const locked = !!estimate?.actualsRecordedAtUtc
  const saveRouting = (approved: boolean) =>
    run(() => api.put(`/estimates/${estimate!.id}`, { operations: ops, approved }), approved ? 'Estimate approved.' : 'Routing saved and repriced.')

  return (
    <>
      <h2>{part.partNumber}: part details</h2>
      <div className="card">
        <div className="grid">
          <div><label htmlFor="pn">Part number</label><input id="pn" value={part.partNumber} disabled={!canEdit} onChange={e => setPart({ ...part, partNumber: e.target.value })} /></div>
          <div><label htmlFor="rev">Revision</label><input id="rev" value={part.revision ?? ''} disabled={!canEdit} onChange={e => setPart({ ...part, revision: e.target.value })} /></div>
          <div><label htmlFor="mat">Material</label>
            <select id="mat" value={part.material ?? ''} disabled={!canEdit} onChange={e => setPart({ ...part, material: e.target.value })}>
              <option value="">Choose a material</option>
              {part.material && !materials.includes(part.material) && <option value={part.material}>{part.material} (no cutting data)</option>}
              {materials.map(m => <option key={m}>{m}</option>)}
            </select></div>
          <div><label htmlFor="stock">Stock cost per part ($)</label><input id="stock" type="number" min="0" step="any" value={part.stockCostEach} disabled={!canEdit} onChange={e => setPart({ ...part, stockCostEach: Number(e.target.value) })} /></div>
        </div>
        <p className="lead" style={{ marginTop: 12 }}>Files: {part.modelFile ? 'solid model' : 'no solid model'}, {part.printFile ? 'print' : 'no print'}</p>
        {part.boundingXIn != null && <div className="grid" style={{ marginBottom: 12 }}>
          <div><label>Size from the model (in)</label><strong>{part.boundingXIn} x {part.boundingYIn} x {part.boundingZIn}</strong></div>
          <div><label>Part volume</label><strong>{part.volumeIn3?.toFixed(2)} in3</strong></div>
          <div><label>Material to remove from a block that size</label><strong>{part.stockRemovalIn3?.toFixed(2)} in3</strong></div>
          <div><label>Smallest inside corner radius</label><strong>{part.minInternalRadiusIn != null ? `${part.minInternalRadiusIn} in` : 'None found'}</strong></div>
          <div><label>Sides the tool must reach</label><strong>{part.setupDirections ?? 'None found'}</strong></div>
          <div><label>Shape</label><strong>{part.shapeClass ?? 'Not classified'}</strong></div>
          <div><label>Measured by</label><strong>{part.geometryEngine}</strong></div>
        </div>}
        {part.modelFile && part.boundingXIn == null && <div className="msg warn">This model was read with the basic reader, so hole depths, pockets and part size were not measured.</div>}
        {canEdit && <div className="row">
          <button className="primary" onClick={() => run(() => api.put(`/parts/${part.id}`, part), 'Part details saved.')}>Save part details</button>
          {part.printFile && <button onClick={() => run(() => api.post<PrintMatch>(`/parts/${part.id}/read-print`, {}), printSummary)}>Read print with AI</button>}
        </div>}
      </div>

      <h2>Features</h2>
      <table>
        <thead><tr><th>Type</th><th>Dia (in)</th><th>Depth (in)</th><th>Area (in2)</th><th>Count</th><th>Reach</th><th>Tolerance</th><th>GD&amp;T</th><th>Thread</th><th>Source</th><th>Confirmed</th><th></th></tr></thead>
        <tbody>
          {features.length === 0 && <tr><td colSpan={12}>No features yet. Add them, or read the print with AI.</td></tr>}
          {features.map((f, i) => (
            <tr key={i} title={f.reviewFlag ?? undefined}>
              <td><select aria-label="Feature type" value={f.type} onChange={e => setFeature(i, { type: e.target.value })}>{featureTypes.map(t => <option key={t}>{t}</option>)}</select></td>
              <td><input aria-label="Diameter" type="number" step="any" style={{ width: 90 }} value={f.diameterIn ?? ''} onChange={e => setFeature(i, { diameterIn: num(e.target.value) })} /></td>
              <td><input aria-label="Depth" type="number" step="any" style={{ width: 90 }} value={f.depthIn ?? ''} onChange={e => setFeature(i, { depthIn: num(e.target.value) })} /></td>
              <td><input aria-label="Area" type="number" step="any" style={{ width: 80 }} value={f.areaIn2 ?? ''} onChange={e => setFeature(i, { areaIn2: num(e.target.value) })} /></td>
              <td><input aria-label="Count" type="number" min="1" style={{ width: 70 }} value={f.count} onChange={e => setFeature(i, { count: Number(e.target.value) })} /></td>
              <td>{[f.through == null ? '' : f.through ? 'Through' : 'Blind', f.direction ?? ''].filter(Boolean).join(', ')}</td>
              <td><input aria-label="Tolerance" style={{ width: 110 }} value={f.tolerance ?? ''} onChange={e => setFeature(i, { tolerance: e.target.value })} /></td>
              <td><input aria-label="GD&T callout" style={{ width: 110 }} value={f.gdtCallout ?? ''} onChange={e => setFeature(i, { gdtCallout: e.target.value })} /></td>
              <td><input aria-label="Thread callout" style={{ width: 110 }} value={f.threadCallout ?? ''} onChange={e => setFeature(i, { threadCallout: e.target.value })} /></td>
              <td>{f.source}{f.reviewFlag && <> <span className="tag dummy">Review</span><div className="flag">{f.reviewFlag}</div></>}</td>
              <td><input type="checkbox" aria-label="Confirmed" checked={f.confirmed} onChange={e => setFeature(i, { confirmed: e.target.checked, reviewFlag: e.target.checked ? null : f.reviewFlag })} /></td>
              <td><button onClick={() => setFeatures(fs => fs.filter((_, j) => j !== i))}>Remove</button></td>
            </tr>
          ))}
        </tbody>
      </table>
      {canEdit && <div className="row" style={{ marginTop: 8 }}>
        <button onClick={() => setFeatures(fs => [...fs, { type: 'Hole', count: 1, source: 'Manual', confirmed: true }])}>Add feature</button>
        <button className="primary" onClick={() => run(() => api.put(`/parts/${part.id}/features`, features), 'Features saved.')}>Save features</button>
      </div>}

      <h2>Routing and per-tool time</h2>
      {!estimate && <div className="card row">
        <span>No routing yet.</span>
        {canEdit && <button className="primary" onClick={() => run(() => api.post(`/components/${component.id}/estimates/draft`, {}), 'Routing drafted.')}>Draft routing</button>}
        <span>Uses the plan drafter chosen in AI settings. Human only starts an empty routing.</span>
      </div>}
      {estimate && <>
        <p className="lead">Version {estimate.version}, drafted by {estimate.draftedBy === 'HumanOnly' ? 'a person' : `${estimate.draftedBy} (${estimate.model})`}
          {estimate.approved ? ', approved' : ''}. {estimate.draftNotes}</p>
        {price && !price.complete && <div className="msg warn">{price.warnings.join(' ')}</div>}
        {ops.map((op, i) => {
          const priced = price?.operations[i]
          return (
            <div className="card" key={i}>
              <div className="grid">
                <div><label>Op {(i + 1) * 10}: machine</label>
                  <select aria-label="Machine" value={op.machineCode} onChange={e => setOp(i, { machineCode: e.target.value })}>
                    {!machines.some(m => m.machine.code === op.machineCode) && <option value={op.machineCode}>{op.machineCode || 'Choose a machine'}</option>}
                    {machines.map(m => <option key={m.machine.code} value={m.machine.code}>{m.machine.code} ({money(m.rate.rateUsed)}/hr)</option>)}
                  </select></div>
                <div><label>Description</label><input aria-label="Description" value={op.description} onChange={e => setOp(i, { description: e.target.value })} /></div>
                <div><label>Setup number</label><input aria-label="Setup number" type="number" min="1" value={op.setupNumber} onChange={e => setOp(i, { setupNumber: Number(e.target.value) })} /></div>
                <div><label>Setup minutes</label><input aria-label="Setup minutes" type="number" min="0" step="any" value={op.setupMinutes} onChange={e => setOp(i, { setupMinutes: Number(e.target.value) })} /></div>
              </div>
              <table style={{ marginTop: 12 }}>
                <thead><tr><th>Tool</th><th>Operation</th><th>Feature type</th><th>Volume (in3)</th><th>Area (in2)</th><th>Hole depth (in)</th><th>Holes</th>
                  <th className="num">Cut min</th><th className="num">Non-cut min</th><th className="num" title="Correction learned from finished jobs. 1.00 means no correction.">Learned factor</th><th className="num">Min per part</th><th className="num">RPM / feed</th><th></th></tr></thead>
                <tbody>
                  {op.toolPasses.map((p, k) => {
                    const pp = priced?.toolPasses[k]
                    const hole = holeOps.includes(p.operationType)
                    return (
                      <tr key={k} title={pp?.warning ?? undefined}>
                        <td><select aria-label="Tool" value={p.toolCode} onChange={e => setPass(i, k, { toolCode: e.target.value })}>
                          {!tools.some(t => t.code === p.toolCode) && <option value={p.toolCode}>{p.toolCode}</option>}
                          {tools.map(t => <option key={t.code} value={t.code}>{t.code}</option>)}</select></td>
                        <td><select aria-label="Operation type" value={p.operationType} onChange={e => setPass(i, k, { operationType: e.target.value })}>{operationTypes.map(t => <option key={t}>{t}</option>)}</select></td>
                        <td><select aria-label="Feature type" value={p.featureType} onChange={e => setPass(i, k, { featureType: e.target.value })}>{passFeatureTypes.map(t => <option key={t}>{t}</option>)}</select></td>
                        <td><input aria-label="Volume" type="number" step="any" style={{ width: 80 }} disabled={hole} value={p.volumeIn3 ?? ''} onChange={e => setPass(i, k, { volumeIn3: num(e.target.value) })} /></td>
                        <td><input aria-label="Area" type="number" step="any" style={{ width: 80 }} disabled={hole} value={p.areaIn2 ?? ''} onChange={e => setPass(i, k, { areaIn2: num(e.target.value) })} /></td>
                        <td><input aria-label="Hole depth" type="number" step="any" style={{ width: 80 }} disabled={!hole} value={p.holeDepthIn ?? ''} onChange={e => setPass(i, k, { holeDepthIn: num(e.target.value) })} /></td>
                        <td><input aria-label="Hole count" type="number" min="0" style={{ width: 60 }} disabled={!hole} value={p.holeCount} onChange={e => setPass(i, k, { holeCount: Number(e.target.value) })} /></td>
                        <td className="num">{pp?.cutMinutes.toFixed(2)}</td><td className="num">{pp?.nonCutMinutes.toFixed(2)}</td>
                        <td className="num">{(pp?.calibrationFactor ?? p.calibrationFactor).toFixed(2)}</td>
                        <td className="num"><strong>{pp?.warning ? 'Not priced' : pp?.minutes.toFixed(2)}</strong></td>
                        <td className="num">{pp?.rpm ? `${pp.rpm.toLocaleString()} / ${pp.feedIpm}${pp.speedCapped ? ' (capped)' : ''}` : ''}</td>
                        <td><button onClick={() => setOp(i, { toolPasses: op.toolPasses.filter((_, j) => j !== k) })}>Remove</button></td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
              <div className="row" style={{ marginTop: 8 }}>
                {canEdit && <button onClick={() => setOp(i, { toolPasses: [...op.toolPasses, newPass()] })}>Add tool pass</button>}
                {canEdit && <button onClick={() => setOps(os => os.filter((_, j) => j !== i))}>Remove operation</button>}
                {priced && <span>Run {priced.runMinutesPerPart.toFixed(2)} min per part at {money(priced.ratePerHour)}/hr = {money(priced.runCostPerPart)}; setup {money(priced.setupCost)}</span>}
              </div>
            </div>
          )
        })}
        {locked && <div className="msg warn">Actual times are recorded against this version, so its routing is locked. Draft a new version to make changes.</div>}
        {canEdit && locked && <div className="row"><button onClick={() => run(() => api.post(`/components/${component.id}/estimates/draft`, {}), 'New routing version drafted.')}>Draft a new version</button></div>}
        {canEdit && !locked && <div className="row">
          <button onClick={() => setOps(os => [...os, { setupNumber: os.length + 1, machineCode: machines[0]?.machine.code ?? '', description: '', setupMinutes: 0, toolPasses: [] }])}>Add operation</button>
          <button className="primary" onClick={() => saveRouting(false)}>Save and reprice</button>
          <button onClick={() => saveRouting(true)}>Save and approve</button>
          <button onClick={() => run(() => api.post(`/components/${component.id}/estimates/draft`, {}), 'New routing version drafted.')}>Draft a new version</button>
          <button title="Uses the last saved routing" onClick={() => run(() => api.post<{ changed: number; learned: number; total: number }>(`/estimates/${estimate.id}/apply-learning`, {}),
            r => r.learned === 0 ? 'No learned times apply to these tool passes yet. Record actuals on finished jobs first.'
              : `Learned times cover ${r.learned} of ${r.total} tool passes; ${r.changed} changed.${r.changed ? ' The estimate needs approving again.' : ''}`)}>Apply learned times</button>
        </div>}
        {price && <div className="card" style={{ marginTop: 16 }}>
          <div className="grid">
            <div><label>Run time per part</label><strong>{price.runMinutesPerPart.toFixed(2)} min</strong></div>
            <div><label>Setup time</label><strong>{price.setupMinutes.toFixed(0)} min</strong></div>
            <div><label>Total machine hours ({price.quantity} parts)</label><strong>{price.totalHours.toFixed(2)} h</strong></div>
            <div><label>Total cost</label><strong>{money(price.totalCost)}</strong></div>
            <div><label>Price with {(price.markupFraction * 100).toFixed(0)}% markup</label><strong>{money(price.price)}</strong></div>
            <div><label>Unit price</label><strong>{money(price.unitPrice)}</strong></div>
          </div>
          <p className="lead" style={{ marginTop: 12 }}>The times shown reflect the last saved routing. Save to reprice after edits.</p>
        </div>}
      </>}
      {canEdit && estimate && (estimate.approved || locked) && <Actuals estimate={estimate} price={price} run={run} />}
      <SimilarJobs componentId={component.id} />
      {canEdit && <PartChat componentId={component.id} partNumber={part.partNumber} />}
    </>
  )
}
