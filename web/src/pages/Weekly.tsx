import { useEffect, useState } from 'react'
import { api, type Meta, type User } from '../api'

export default function Weekly({ meta, user }: { meta: Meta; user: User }) {
  const [company, setCompany] = useState(user.companyCode ?? meta.companies[0]?.code ?? '')
  const [html, setHtml] = useState('')
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)

  useEffect(() => {
    if (!company) return
    setHtml(''); setMsg(null)
    api<{ html: string }>(`/reports/weekly/${company}`).then(r => setHtml(r.html)).catch(e => setMsg({ kind: 'error', text: e.message }))
  }, [company])

  async function queue() {
    try { await api(`/reports/weekly/${company}/queue`, { method: 'POST' }); setMsg({ kind: 'ok', text: '週報已放入寄件匣，到寄件匣按寄出' }) }
    catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
  }

  return (
    <div>
      <div className="toolbar">
        <h2>業務主管週報</h2>
        {meta.companies.length > 1 && (
          <select value={company} onChange={e => setCompany(e.target.value)}>
            {meta.companies.map(c => <option key={c.code} value={c.code}>{c.name}</option>)}
          </select>
        )}
        <button onClick={queue}>放入寄件匣（寄給業務主管）</button>
      </div>
      {msg && <div className={msg.kind === 'ok' ? 'notice' : 'error'}>{msg.text}</div>}
      <div className="card report" dangerouslySetInnerHTML={{ __html: html || '<p class="muted">產生中…</p>' }} />
    </div>
  )
}
