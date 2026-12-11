import { useEffect, useState } from 'react'
import { api, type ShopRates } from '../api'

const fields: { key: keyof ShopRates; label: string; unit: string; percent?: boolean }[] = [
  { key: 'operatorRatePerHour', label: 'Operator labor rate', unit: '$/hr' },
  { key: 'setupRatePerHour', label: 'Setup / machinist rate', unit: '$/hr' },
  { key: 'programmingRatePerHour', label: 'Programming rate', unit: '$/hr' },
  { key: 'inspectionRatePerHour', label: 'Inspection rate', unit: '$/hr' },
  { key: 'overheadFraction', label: 'Shop overhead', unit: '%', percent: true },
  { key: 'defaultMarkupFraction', label: 'Default markup', unit: '%', percent: true },
  { key: 'electricityCostPerKwh', label: 'Electricity cost', unit: '$/kWh' },
  { key: 'floorSpaceCostPerSqFtYear', label: 'Floor space cost', unit: '$/sq ft/yr' },
  { key: 'shiftHoursPerYear', label: 'Shift hours per year', unit: 'hr/yr' },
  { key: 'minimumOrderCharge', label: 'Minimum order charge', unit: '$' },
  { key: 'defaultToleranceIn', label: 'Default tolerance', unit: 'in' },
]

export default function ShopRatesPage({ canEdit }: { canEdit: boolean }) {
  const [rates, setRates] = useState<ShopRates | null>(null)
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)
  useEffect(() => { api.get<ShopRates>('/shop-rates').then(setRates).catch(e => setMsg({ kind: 'error', text: e.message })) }, [])

  async function save() {
    if (!rates) return
    try {
      setRates(await api.put<ShopRates>('/shop-rates', rates))
      setMsg({ kind: 'ok', text: 'Shop rates saved. Machine rates now use these values.' })
    } catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  return (
    <>
      <h1>Shop rates</h1>
      <p className="lead">Shop-wide rates and assumptions. They feed every machine's hourly rate and every quote.</p>
      {msg && <div className={`msg ${msg.kind}`} role="status">{msg.text}</div>}
      {rates && (
        <div className="card">
          <div className="grid">
            {fields.map(f => (
              <div key={f.key}>
                <label htmlFor={f.key}>{f.label} ({f.unit})</label>
                <input id={f.key} type="number" step="any" disabled={!canEdit}
                  value={f.percent ? +(Number(rates[f.key]) * 100).toFixed(4) : rates[f.key]}
                  onChange={e => {
                    const v = Number(e.target.value)
                    setRates({ ...rates, [f.key]: f.percent ? v / 100 : v })
                  }} />
              </div>
            ))}
          </div>
          {canEdit && <div className="row" style={{ marginTop: 16 }}><button className="primary" onClick={save}>Save shop rates</button></div>}
        </div>
      )}
    </>
  )
}
