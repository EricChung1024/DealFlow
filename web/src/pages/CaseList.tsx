import { useEffect, useMemo, useState } from 'react'
import { api, type CaseListItem, type Meta, type User } from '../api'

const STAGES = ['可行性評估', '提案', '範圍確認', '議價', '簽約']

export function StatusChip({ status }: { status: string }) {
  const cls = { '待補資料': 'warn', '線索': 'info', '進行中': 'ok', '已成交': 'done', '未成交結案': 'muted' }[status] ?? ''
  return <span className={`chip ${cls}`}>{status}</span>
}

export default function CaseList({ meta, user }: { meta: Meta; user: User }) {
  const [rows, setRows] = useState<CaseListItem[]>([])
  const [company, setCompany] = useState('')
  const [onlyNew, setOnlyNew] = useState(false)
  const [err, setErr] = useState('')

  useEffect(() => { api<CaseListItem[]>('/cases').then(setRows).catch(e => setErr(e.message)) }, [])

  const shown = useMemo(() => rows.filter(r => (!company || r.companyCode === company) && (!onlyNew || !r.isLegacy)), [rows, company, onlyNew])
  const counts = STAGES.map(s => shown.filter(r => r.stage === s && !['已成交', '未成交結案'].includes(r.status)).length)

  return (
    <div>
      <div className="toolbar">
        <h2>案件</h2>
        {user.role === 'Admin' && (
          <select value={company} onChange={e => setCompany(e.target.value)}>
            <option value="">全部試用客戶</option>
            {meta.companies.map(c => <option key={c.code} value={c.code}>{c.name}（{c.industry}）</option>)}
          </select>
        )}
        <label className="inline"><input type="checkbox" checked={onlyNew} onChange={e => setOnlyNew(e.target.checked)} /> 只看今天整理的新案</label>
      </div>
      {err && <div className="error">{err}</div>}
      <div className="pipeline">
        {STAGES.map((s, i) => <div key={s} className="stage"><div className="n">{counts[i]}</div><div>{s}</div></div>)}
      </div>
      <table className="grid desk">
        <thead><tr><th>案件編號</th><th>客戶</th><th>窗口</th><th>負責業務</th><th>階段</th><th>狀態</th><th>提醒</th><th>最新報價</th><th>建立</th></tr></thead>
        <tbody>
          {shown.map(r => (
            <tr key={r.id} onClick={() => (location.hash = `#/cases/${r.id}`)} className="clickable">
              <td className="mono">{r.caseNo}{!r.isLegacy && <span className="chip new">新</span>}</td>
              <td>{r.clientCompany}</td>
              <td>{r.contactName}</td>
              <td>{r.owner}</td>
              <td>{r.stage}</td>
              <td><StatusChip status={r.status} /></td>
              <td>
                {r.missingCount > 0 && <span className="chip warn">缺 {r.missingCount}</span>}
                {r.conflictCount > 0 && <span className="chip info">衝突 {r.conflictCount}</span>}
                {r.alertCount > 0 && <span className="chip danger">注意 {r.alertCount}</span>}
              </td>
              <td className="small">{r.latestQuote ?? ''}</td>
              <td className="small">{r.createdOn}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="case-cards">
        {shown.map(r => (
          <a key={r.id} className={`case-card st-${r.status}`} href={`#/cases/${r.id}`}>
            <div className="cc-top"><span className="mono">{r.caseNo}{!r.isLegacy && <span className="chip new">新</span>}</span><StatusChip status={r.status} /></div>
            <div className="cc-name">{r.clientCompany}</div>
            <div className="cc-meta">{r.contactName}｜{r.owner}｜{r.stage}</div>
            <div className="cc-tags">
              {r.missingCount > 0 && <span className="chip warn">缺 {r.missingCount}</span>}
              {r.conflictCount > 0 && <span className="chip info">衝突 {r.conflictCount}</span>}
              {r.alertCount > 0 && <span className="chip danger">注意 {r.alertCount}</span>}
              {r.latestQuote && <span className="small muted">{r.latestQuote}</span>}
            </div>
          </a>
        ))}
      </div>
    </div>
  )
}
