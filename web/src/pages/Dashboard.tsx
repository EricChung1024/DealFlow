import { useEffect, useState } from 'react'
import { api, money, type Dashboard as D, type Meta, type User } from '../api'

const STATUS_COLOR: Record<string, string> = { 待補資料: '#d49a3a', 線索: '#5d7f9f', 進行中: '#2f6b55', 已成交: '#c2402b', 未成交結案: '#a59d8c' }
const wan = (n: number) => (n >= 1e8 ? (n / 1e8).toFixed(1) + ' 億' : n >= 1e4 ? Math.round(n / 1e4).toLocaleString('zh-TW') + ' 萬' : money(n))

function Kpi({ label, value, sub, tone, href }: { label: string; value: string; sub?: string; tone?: string; href?: string }) {
  const body = <><div className="kpi-label">{label}</div><div className="kpi-value">{value}</div>{sub && <div className="kpi-sub">{sub}</div>}</>
  return href ? <a className={`kpi ${tone ?? ''}`} href={href}>{body}</a> : <div className={`kpi ${tone ?? ''}`}>{body}</div>
}

function Funnel({ data }: { data: D['stages'] }) {
  const max = Math.max(1, ...data.map(d => d.count))
  return (
    <div className="bars">
      {data.map(d => (
        <div key={d.stage} className="bar-row">
          <div className="bar-name">{d.stage}</div>
          <div className="bar-track"><div className="bar-fill" style={{ width: `${(d.count / max) * 100}%` }} /></div>
          <div className="bar-num">{d.count}</div>
        </div>
      ))}
    </div>
  )
}

function Donut({ data }: { data: D['statuses'] }) {
  const total = data.reduce((s, d) => s + d.count, 0) || 1
  const r = 52, c = 2 * Math.PI * r
  let off = 0
  return (
    <div className="donut-wrap">
      <svg viewBox="0 0 140 140" width="150" height="150" role="img" aria-label="案件狀態分布">
        <circle cx="70" cy="70" r={r} fill="none" stroke="var(--line)" strokeWidth="18" />
        {data.filter(d => d.count > 0).map(d => {
          const len = (d.count / total) * c
          const el = <circle key={d.status} cx="70" cy="70" r={r} fill="none" stroke={STATUS_COLOR[d.status]} strokeWidth="18"
            strokeDasharray={`${len} ${c - len}`} strokeDashoffset={-off} transform="rotate(-90 70 70)" />
          off += len; return el
        })}
        <text x="70" y="68" textAnchor="middle" fontSize="22" fontWeight="700" fill="currentColor">{total}</text>
        <text x="70" y="86" textAnchor="middle" fontSize="11" fill="var(--muted)">全部案件</text>
      </svg>
      <ul className="legend-list">
        {data.map(d => <li key={d.status}><span className="dot" style={{ background: STATUS_COLOR[d.status] }} />{d.status}<b>{d.count}</b></li>)}
      </ul>
    </div>
  )
}

function Trend({ data }: { data: D['trend'] }) {
  if (data.length === 0) return <div className="muted">還沒有報價</div>
  const W = 520, H = 190, pl = 58, pb = 28, pt = 12, pr = 10
  const max = Math.max(...data.map(d => d.amount)) || 1
  const bw = (W - pl - pr) / data.length
  return (
    <svg viewBox={`0 0 ${W} ${H}`} className="chart" role="img" aria-label="每週報價金額">
      {[0, 0.5, 1].map(t => {
        const y = pt + (H - pt - pb) * (1 - t)
        return <g key={t}><line x1={pl} x2={W - pr} y1={y} y2={y} stroke="var(--line)" /><text x={pl - 6} y={y + 4} textAnchor="end" fontSize="10" fill="var(--muted)">{wan(max * t)}</text></g>
      })}
      {data.map((d, i) => {
        const h = (H - pt - pb) * (d.amount / max)
        const x = pl + i * bw + bw * 0.18
        return (
          <g key={d.week}>
            <rect x={x} y={H - pb - h} width={bw * 0.64} height={Math.max(h, 1)} rx="1" fill="var(--ink)"><title>{`${d.week} 起：${d.count} 份，${money(d.amount)} 元`}</title></rect>
            <text x={x + bw * 0.32} y={H - 10} textAnchor="middle" fontSize="10" fill="var(--muted)">{d.week.slice(5).replace('-', '/')}</text>
          </g>
        )
      })}
    </svg>
  )
}

function Sales({ data }: { data: D['sales'] }) {
  const max = Math.max(1, ...data.map(d => d.quoted))
  return (
    <div className="bars">
      {data.map(d => (
        <div key={d.name} className="sales-row">
          <div className="bar-name">{d.name}</div>
          <div className="bar-track"><div className="bar-fill alt" style={{ width: `${(d.quoted / max) * 100}%` }} /></div>
          <div className="sales-num">{wan(d.quoted)}</div>
          <div className="sales-meta">進行 {d.open}｜成交 {d.won}｜結案 {d.lost}</div>
        </div>
      ))}
    </div>
  )
}

export default function Dashboard({ meta, user }: { meta: Meta; user: User }) {
  const [d, setD] = useState<D | null>(null)
  const [company, setCompany] = useState('')
  const [err, setErr] = useState('')
  useEffect(() => { api<D>('/dashboard' + (company ? `?company=${company}` : '')).then(setD).catch(e => setErr(e.message)) }, [company])
  if (err) return <div className="error">{err}</div>
  if (!d) return <div className="muted">載入中…</div>
  const k = d.kpi
  return (
    <div className="dash">
      <div className="toolbar">
        <h2>儀表板</h2>
        {user.role === 'Admin' && (
          <select value={company} onChange={e => setCompany(e.target.value)}>
            <option value="">全部試用客戶</option>
            {meta.companies.map(c => <option key={c.code} value={c.code}>{c.name}</option>)}
          </select>
        )}
        <span className="muted small">資料截至 {d.today}</span>
      </div>

      <div className="kpis">
        <Kpi label="進行中案件" value={String(k.open)} sub={`其中待補資料 ${k.incomplete}`} href="#/cases" />
        <Kpi label="近 7 天新案" value={String(k.newThisWeek)} />
        <Kpi label="成交率" value={k.winRate === null ? '—' : `${Math.round(k.winRate * 100)}%`} sub={`成交 ${k.won}／結案未成交 ${k.lost}`} tone="good" />
        <Kpi label="報價總額（未稅）" value={wan(k.quotedAmount)} sub="不含已作廢" />
        <Kpi label="逾期／今天到期追問" value={String(k.overdue)} tone={k.overdue > 0 ? 'bad' : ''} />
        <Kpi label="等待核准" value={String(k.pendingApproval)} tone={k.pendingApproval > 0 ? 'warn' : ''} />
      </div>

      <div className="grid2">
        <section className="card"><h3>各階段案件數（進行中）</h3><Funnel data={d.stages} /></section>
        <section className="card"><h3>案件狀態</h3><Donut data={d.statuses} /></section>
        <section className="card wide"><h3>每週報價金額</h3><Trend data={d.trend} /></section>
        <section className="card wide"><h3>業務績效（報價金額）</h3><Sales data={d.sales} /></section>
        <section className="card">
          <h3>要處理：逾期追問（{d.overdue.length}）</h3>
          {d.overdue.length === 0 ? <div className="muted">沒有逾期</div> : d.overdue.map(o => (
            <a key={o.caseId + o.due} className="todo" href={`#/cases/${o.caseId}`}>
              <span className={`chip ${o.state === '逾期' ? 'danger' : 'warn'}`}>{o.state}</span> {o.clientCompany}<span className="muted small">　{o.owner}｜到期 {o.due}</span>
            </a>
          ))}
        </section>
        <section className="card">
          <h3>報價快到期（{d.expiring.length}）</h3>
          {d.expiring.length === 0 ? <div className="muted">沒有</div> : d.expiring.map(o => (
            <a key={o.quoteNo} className="todo" href={`#/cases/${o.caseId}`}>
              <span className={`chip ${o.expired ? 'danger' : 'warn'}`}>{o.expired ? '已過期 ' : '到期 '}{o.validUntil.slice(5).replace('-', '/')}</span> {o.clientCompany}<span className="muted small">　{o.owner}｜{wan(o.price)}</span>
            </a>
          ))}
          {d.pending.length > 0 && <>
            <h3 className="mt">等待核准（{d.pending.length}）</h3>
            {d.pending.map(o => <a key={o.quoteNo} className="todo" href={`#/cases/${o.caseId}`}><span className="chip info">待核准</span> {o.clientCompany}<span className="muted small">　{wan(o.price)}</span></a>)}
          </>}
        </section>
      </div>
    </div>
  )
}
