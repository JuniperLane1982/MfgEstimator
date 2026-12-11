import { useEffect, useState } from 'react'
import { api, money, type ImportResult, type Machine, type MachineRow } from '../api'

const blank: Machine = {
  id: 0, code: '', name: '', type: '3-axis VMC', axes: 3, pallets: 0, probing: false, throughSpindleCoolant: false,
  operatorsPerMachine: 1, unattendedCapable: false, active: true,
}
const types = ['3-axis VMC', '4-axis VMC', '5-axis VMC', 'HMC', 'CNC lathe', 'Lathe with live tooling', 'Mill-turn', 'Swiss', 'Wire EDM', 'Sinker EDM', 'Grinder', 'Other']

type NumKey = 'axes' | 'xTravelIn' | 'yTravelIn' | 'zTravelIn' | 'maxSpindleRpm' | 'spindlePowerHp' | 'maxCuttingFeedIpm' | 'toolCapacity' | 'toolChangeSeconds' | 'purchasePrice' | 'depreciationYears' | 'annualMaintenance' | 'floorSpaceSqFt' | 'powerDrawKw' | 'operatorsPerMachine' | 'overrideRatePerHour'
const numbers: { key: NumKey; label: string }[] = [
  { key: 'axes', label: 'Axes' },
  { key: 'xTravelIn', label: 'X travel (in)' }, { key: 'yTravelIn', label: 'Y travel (in)' }, { key: 'zTravelIn', label: 'Z travel (in)' },
  { key: 'maxSpindleRpm', label: 'Max spindle RPM' }, { key: 'spindlePowerHp', label: 'Spindle power (hp)' },
  { key: 'maxCuttingFeedIpm', label: 'Max cutting feed (in/min)' }, { key: 'toolCapacity', label: 'Tool capacity' },
  { key: 'toolChangeSeconds', label: 'Tool change time (s)' },
  { key: 'purchasePrice', label: 'Purchase price ($)' }, { key: 'depreciationYears', label: 'Depreciation (years)' },
  { key: 'annualMaintenance', label: 'Annual maintenance ($/yr)' }, { key: 'floorSpaceSqFt', label: 'Floor space (sq ft)' },
  { key: 'powerDrawKw', label: 'Power draw (kW)' }, { key: 'operatorsPerMachine', label: 'Operators per machine' },
  { key: 'overrideRatePerHour', label: 'Override rate ($/hr), optional' },
]

export default function Machines({ canEdit }: { canEdit: boolean }) {
  const [rows, setRows] = useState<MachineRow[]>([])
  const [editing, setEditing] = useState<Machine | null>(null)
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error' | 'warn'; text: string } | null>(null)
  const [includeTools, setIncludeTools] = useState(false)

  const load = () => api.get<MachineRow[]>('/machines').then(setRows).catch(e => setMsg({ kind: 'error', text: e.message }))
  useEffect(() => { load() }, [])

  async function save() {
    if (!editing) return
    try {
      if (editing.id) await api.put(`/machines/${editing.id}`, editing)
      else await api.post('/machines', editing)
      setEditing(null)
      setMsg({ kind: 'ok', text: `Machine ${editing.code} saved.` })
      await load()
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  async function remove(m: Machine) {
    try {
      await api.del(`/machines/${m.id}`)
      setEditing(null)
      setMsg({ kind: 'ok', text: `Machine ${m.code} deleted.` })
      await load()
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  async function importFile(file: File) {
    const form = new FormData()
    form.append('file', file)
    form.append('includeToolLibrary', String(includeTools))
    try {
      const r = await api.upload<ImportResult>('/shop-data/import', form)
      const text = `Imported: ${r.machinesAdded} machines added, ${r.machinesUpdated} updated` +
        (includeTools ? `, ${r.toolsAdded + r.toolsUpdated} tools, ${r.cuttingRowsAdded + r.cuttingRowsUpdated} cutting rows` : '') +
        (r.shopRatesUpdated ? ', shop rates updated.' : '.') +
        (r.warnings.length ? ` Warnings: ${r.warnings.join(' ')}` : '')
      setMsg({ kind: r.warnings.length ? 'warn' : 'ok', text })
      await load()
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  return (
    <>
      <h1>Machines and rates</h1>
      <p className="lead">Each machine's hourly rate is built from ownership, floor space, power, labor and overhead. An override rate wins when set.</p>
      {msg && <div className={`msg ${msg.kind}`} role="status">{msg.text}</div>}

      {canEdit && (
        <div className="card row">
          <button className="primary" onClick={() => setEditing({ ...blank })}>Add machine</button>
          <span>or import the shop data workbook (.xlsx):</span>
          <input type="file" accept=".xlsx" style={{ width: 'auto' }} aria-label="Shop data workbook"
            onChange={e => { const f = e.target.files?.[0]; if (f) importFile(f); e.target.value = '' }} />
          <label className="check"><input type="checkbox" checked={includeTools} onChange={e => setIncludeTools(e.target.checked)} />Also import Tools and Cutting Data sheets</label>
        </div>
      )}

      {editing && (
        <div className="card">
          <h2 style={{ marginTop: 0 }}>{editing.id ? `Edit ${editing.code}` : 'New machine'}</h2>
          <div className="grid">
            <div><label htmlFor="code">Machine ID</label><input id="code" value={editing.code} onChange={e => setEditing({ ...editing, code: e.target.value })} /></div>
            <div><label htmlFor="name">Name</label><input id="name" value={editing.name} onChange={e => setEditing({ ...editing, name: e.target.value })} /></div>
            <div><label htmlFor="make">Make</label><input id="make" value={editing.make ?? ''} onChange={e => setEditing({ ...editing, make: e.target.value })} /></div>
            <div><label htmlFor="model">Model</label><input id="model" value={editing.model ?? ''} onChange={e => setEditing({ ...editing, model: e.target.value })} /></div>
            <div><label htmlFor="type">Type</label>
              <select id="type" value={editing.type} onChange={e => setEditing({ ...editing, type: e.target.value })}>
                {types.map(t => <option key={t}>{t}</option>)}
              </select></div>
            {numbers.map(n => (
              <div key={n.key}>
                <label htmlFor={n.key}>{n.label}</label>
                <input id={n.key} type="number" step="any" value={editing[n.key] ?? ''}
                  onChange={e => setEditing({ ...editing, [n.key]: e.target.value === '' ? (n.key === 'axes' || n.key === 'operatorsPerMachine' ? 0 : null) : Number(e.target.value) })} />
              </div>
            ))}
          </div>
          <div className="row" style={{ marginTop: 12 }}>
            <label className="check"><input type="checkbox" checked={editing.probing} onChange={e => setEditing({ ...editing, probing: e.target.checked })} />Probing</label>
            <label className="check"><input type="checkbox" checked={editing.unattendedCapable} onChange={e => setEditing({ ...editing, unattendedCapable: e.target.checked })} />Unattended capable</label>
            <label className="check"><input type="checkbox" checked={editing.active} onChange={e => setEditing({ ...editing, active: e.target.checked })} />Active</label>
          </div>
          <div className="row" style={{ marginTop: 16 }}>
            <button className="primary" onClick={save}>Save machine</button>
            <button onClick={() => setEditing(null)}>Cancel</button>
            {editing.id > 0 && <button onClick={() => remove(editing)}>Delete machine</button>}
          </div>
        </div>
      )}

      <table>
        <thead><tr>
          <th>Machine</th><th>Name</th><th>Type</th>
          <th className="num">Ownership</th><th className="num">Floor + power</th><th className="num">Labor</th>
          <th className="num">Overhead</th><th className="num">Calculated</th><th className="num">Override</th>
          <th className="num">Rate used ($/hr)</th><th className="num">Unattended</th><th></th>
        </tr></thead>
        <tbody>
          {rows.length === 0 && <tr><td colSpan={12}>No machines yet. Add one or import the shop data workbook.</td></tr>}
          {rows.map(({ machine: m, rate: r }) => (
            <tr key={m.id}>
              <td className="key">{m.code}{!m.active && ' (inactive)'}</td><td>{m.name}</td><td>{m.type}</td>
              <td className="num">{money(r.ownership)}</td><td className="num">{money(r.floorAndPower)}</td>
              <td className="num">{money(r.labor)}</td><td className="num">{money(r.overhead)}</td>
              <td className="num">{money(r.calculated)}</td><td className="num">{money(r.override)}</td>
              <td className="num"><strong>{money(r.rateUsed)}</strong></td><td className="num">{money(r.unattendedRate)}</td>
              <td>{canEdit && <button onClick={() => setEditing({ ...m })}>Edit</button>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  )
}
