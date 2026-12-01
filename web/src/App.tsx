import { useCallback, useEffect, useState } from 'react'
import { api, hasToken, setToken, type Meta, type User } from './api'
import Login from './pages/Login'
import CaseList from './pages/CaseList'
import CaseView from './pages/CaseView'
import Outbox from './pages/Outbox'
import Weekly from './pages/Weekly'
import Settings from './pages/Settings'
import Flow from './pages/Flow'
import Dashboard from './pages/Dashboard'

// 簡單的 #/路徑 導覽，不另外引入路由套件
function useHash() {
  const [hash, setHash] = useState(location.hash || '#/dashboard')
  useEffect(() => {
    const on = () => setHash(location.hash || '#/dashboard')
    window.addEventListener('hashchange', on)
    return () => window.removeEventListener('hashchange', on)
  }, [])
  return hash
}

export default function App() {
  const [user, setUser] = useState<User | null>(null)
  const [meta, setMeta] = useState<Meta | null>(null)
  const [checking, setChecking] = useState(hasToken())
  const hash = useHash()

  const load = useCallback(async () => {
    try {
      const [u, m] = await Promise.all([api<User>('/auth/me'), api<Meta>('/meta')])
      setUser(u); setMeta(m)
    } catch { setToken(''); setUser(null) } finally { setChecking(false) }
  }, [])
  useEffect(() => { if (hasToken()) load() }, [load])

  if (checking) return <div className="center muted">載入中…</div>
  if (!user || !meta) return <Login onLogin={() => { setChecking(true); load() }} />

  const [, page, id] = hash.split('/')
  const nav = [
    ['dashboard', '儀表板', '📊'], ['cases', '案件', '📁'], ['outbox', '寄件匣', '✉️'], ['weekly', '週報', '📰'], ['flow', '流程圖', '🧭'], ['settings', '設定', '⚙️'],
  ]
  return (
    <div className="app">
      <header className="top">
        <div className="brand"><span className="seal" aria-hidden>案</span><div className="brand-name">業務案件系統<span className="small">千早數位｜試用版</span></div></div>
        <nav>{nav.map(([k, label, icon]) => <a key={k} href={`#/${k}`} className={page === k ? 'active' : ''}><span className="ico" aria-hidden>{icon}</span><span>{label}</span></a>)}</nav>
        <div className="who">
          <span className="today" title="題目設定的「今天」">今天 {meta.today}</span>
          <span>{user.displayName}{user.companyCode ? `｜${meta.companies.find(c => c.code === user.companyCode)?.name}` : ''}</span>
          <button className="link" onClick={() => { setToken(''); setUser(null); location.hash = '#/dashboard' }}>切換身分</button>
        </div>
      </header>
      <main>
        {page === 'dashboard' && <Dashboard meta={meta} user={user} />}
        {page === 'cases' && !id && <CaseList meta={meta} user={user} />}
        {page === 'cases' && id && <CaseView id={Number(id)} user={user} />}
        {page === 'outbox' && <Outbox meta={meta} />}
        {page === 'weekly' && <Weekly meta={meta} user={user} />}
        {page === 'flow' && <Flow />}
        {page === 'settings' && <Settings meta={meta} user={user} onReset={load} />}
      </main>
    </div>
  )
}
