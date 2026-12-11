import { useEffect, useState } from 'react'
import { api, type CuttingRow, type MachineRow, type Tool } from '../api'

export default function ToolLibrary() {
  const [tools, setTools] = useState<Tool[]>([])
  const [source, setSource] = useState('')
  const [rows, setRows] = useState<CuttingRow[]>([])
  const [machines, setMachines] = useState<MachineRow[]>([])
  const [machineCode, setMachineCode] = useState('')
  const [toolFilter, setToolFilter] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    api.get<{ source: string; tools: Tool[] }>('/tools').then(r => { setTools(r.tools); setSource(r.source) }).catch(e => setError(e.message))
    api.get<MachineRow[]>('/machines').then(setMachines).catch(e => setError(e.message))
  }, [])
  useEffect(() => {
    const q = machineCode ? `?machineCode=${encodeURIComponent(machineCode)}` : ''
    api.get<CuttingRow[]>(`/cutting-data${q}`).then(setRows).catch(e => setError(e.message))
  }, [machineCode])

  const shown = toolFilter ? rows.filter(r => r.data.toolCode === toolFilter) : rows
  return (
    <>
      <h1>Tool library</h1>
      <p className="lead">
        Cutting data is kept per tool, material, operation and feature type, so one tool can rough and finish with different
        parameters. RPM, feed and MRR are calculated, and capped by the machine you pick.
      </p>
      {source === 'BuiltIn' && <div className="msg warn">Built-in library with placeholder data, not cutting recommendations. Your real tool library can be connected later under Access and integrations.</div>}
      {error && <div className="msg error" role="alert">{error}</div>}

      <h2>Tools</h2>
      <table>
        <thead><tr><th>Tool</th><th>Description</th><th>Type</th><th className="num">Dia (in)</th><th className="num">Flutes</th><th>Material</th><th>Coating</th></tr></thead>
        <tbody>{tools.map(t => (
          <tr key={t.id}><td className="key">{t.code}</td><td>{t.description}</td><td>{t.type}</td>
            <td className="num">{t.diameterIn.toFixed(4)}</td><td className="num">{t.flutes}</td><td>{t.toolMaterial}</td><td>{t.coating}</td></tr>
        ))}</tbody>
      </table>

      <h2>Cutting data</h2>
      <div className="card row">
        <div><label htmlFor="tool">Tool</label>
          <select id="tool" value={toolFilter} onChange={e => setToolFilter(e.target.value)}>
            <option value="">All tools</option>{tools.map(t => <option key={t.code} value={t.code}>{t.code}</option>)}
          </select></div>
        <div><label htmlFor="machine">Cap speeds for machine</label>
          <select id="machine" value={machineCode} onChange={e => setMachineCode(e.target.value)}>
            <option value="">No machine limit</option>{machines.map(m => <option key={m.machine.code} value={m.machine.code}>{m.machine.code}</option>)}
          </select></div>
      </div>
      <table>
        <thead><tr>
          <th>Tool</th><th>Material</th><th>Operation</th><th>Feature type</th><th>Strategy</th>
          <th className="num">SFM</th><th className="num">Chip load (in)</th><th className="num">Axial DOC (in)</th><th className="num">Radial WOC (in)</th>
          <th className="num">RPM</th><th className="num">Feed (in/min)</th><th className="num">MRR (in3/min)</th>
        </tr></thead>
        <tbody>{shown.map(({ data: d, calculated: c }) => (
          <tr key={d.id}>
            <td className="key">{d.toolCode}</td><td>{d.material}</td><td>{d.operation}</td><td>{d.featureType}</td><td>{d.strategy}</td>
            <td className="num">{d.sfm}</td><td className="num">{d.chipLoadIn.toFixed(4)}</td>
            <td className="num">{d.axialDocIn?.toFixed(3)}</td><td className="num">{d.radialWocIn?.toFixed(3)}</td>
            <td className="num">{c ? Math.round(c.rpm).toLocaleString() : ''}{c?.rpmCapped && ' (capped)'}</td>
            <td className="num">{c?.feedIpm.toFixed(1)}{c?.feedCapped && ' (capped)'}</td>
            <td className="num">{c?.mrrIn3PerMin?.toFixed(2)}</td>
          </tr>
        ))}</tbody>
      </table>
    </>
  )
}
