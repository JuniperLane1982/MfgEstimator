import { useEffect, useState } from 'react'
import { NavLink, Navigate, Route, Routes } from 'react-router-dom'
import { api, type Me } from './api'
import AiSettings from './pages/AiSettings'
import Access from './pages/Access'
import Machines from './pages/Machines'
import ShopRatesPage from './pages/ShopRates'
import ToolLibrary from './pages/ToolLibrary'

export default function App() {
  const [me, setMe] = useState<Me | null>(null)
  const [error, setError] = useState('')
  useEffect(() => { api.get<Me>('/me').then(setMe).catch(e => setError(e.message)) }, [])

  const isAdmin = me?.roles.includes('Admin') ?? false
  return (
    <div className="shell">
      <nav className="nav" aria-label="Main">
        <div className="brand">Mfg<span>Estimator</span></div>
        <div className="section">Shop data</div>
        <NavLink to="/machines">Machines and rates</NavLink>
        <NavLink to="/shop-rates">Shop rates</NavLink>
        <NavLink to="/tools">Tool library</NavLink>
        {isAdmin && <>
          <div className="section">Admin</div>
          <NavLink to="/admin/ai">AI settings</NavLink>
          <NavLink to="/admin/access">Access and integrations</NavLink>
        </>}
        <div className="who">{me ? `${me.name} (${me.roles.join(', ')})` : ''}</div>
      </nav>
      <main className="main">
        {error && <div className="msg error" role="alert">Could not reach the API: {error}</div>}
        <Routes>
          <Route path="/" element={<Navigate to="/machines" replace />} />
          <Route path="/machines" element={<Machines canEdit={isAdmin} />} />
          <Route path="/shop-rates" element={<ShopRatesPage canEdit={isAdmin} />} />
          <Route path="/tools" element={<ToolLibrary />} />
          <Route path="/admin/ai" element={<AiSettings />} />
          <Route path="/admin/access" element={<Access />} />
        </Routes>
      </main>
    </div>
  )
}
