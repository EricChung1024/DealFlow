import { useCallback, useEffect, useMemo, useState } from 'react'
import { api, type CaseListItem, type Meta, type User } from '../api'

export const STAGES = ['可行性評估', '提案', '範圍確認', '議價', '簽約']
const CLOSED = ['已成交', '未成交結案']

export function StatusChip({ status }: { status: string }) {
  const cls = { '待補資料': 'warn', '線索': 'info', '進行中': 'ok', '已成交': 'done', '未成交結案': 'muted' }[status] ?? ''
  return <span className={`chip ${cls}`}>{status}</span>
}

function Tags({ r }: { r: CaseListItem }) {
  return <>
    {r.missingCount > 0 && <span className="chip warn">缺 {r.missingCount}</span>}
    {r.conflictCount > 0 && <span className="chip info">衝突 {r.conflictCount}</span>}
    {r.alertCount > 0 && <span className="chip danger">注意 {r.alertCount}</span>}
  </>
}

const store = {
  get<T>(k: string, d: T): T { try { const v = localStorage.getItem('dealflow.' + k); return v ? JSON.parse(v) as T : d } catch { return d } },
  set(k: string, v: unknown) { try { localStorage.setItem('dealflow.' + k, JSON.stringify(v)) } catch { /* 沒有儲存空間也能用 */ } },
}

/* ---------- 看板 ---------- */
function Board({ rows, onMoved }: { rows: CaseListItem[]; onMoved: () => void }) {
  const [drag, setDrag] = useState<CaseListItem | null>(null)
  const [over, setOver] = useState('')
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)
  const open = rows.filter(r => !CLOSED.includes(r.status))

  async function drop(stage: string) {
    const c = drag; setDrag(null); setOver('')
    if (!c || c.stage === stage) return
    const from = STAGES.indexOf(c.stage), to = STAGES.indexOf(stage)
    if (to < from) return setMsg({ kind: 'error', text: '案件不能退回前一階段。' })
    if (to > from + 1) return setMsg({ kind: 'error', text: `「${c.clientCompany}」要一階一階往下走，請先移到「${STAGES[from + 1]}」。` })
    try {
      await api(`/cases/${c.id}/advance`, { method: 'POST' })
      setMsg({ kind: 'ok', text: `「${c.clientCompany}」已移到「${stage}」。` }); onMoved()
    } catch (e) { setMsg({ kind: 'error', text: `「${c.clientCompany}」沒有移動：${(e as Error).message}` }) }
  }

  return (
    <>
      {msg && <div className={msg.kind === 'ok' ? 'notice' : 'error'} role="status">{msg.text}</div>}
      <div className="board">
        {STAGES.map(stage => {
          const items = open.filter(r => r.stage === stage)
          return (
            <section key={stage} className={`lane ${over === stage ? 'over' : ''}`}
              onDragOver={e => { e.preventDefault(); setOver(stage) }} onDragLeave={() => setOver('')} onDrop={() => drop(stage)}>
              <header><span>{stage}</span><b>{items.length}</b></header>
              <div className="lane-body">
                {items.map(r => (
                  <a key={r.id} href={`#/cases/${r.id}`} draggable className={`kcard st-${r.status} ${drag?.id === r.id ? 'dragging' : ''}`}
                    onDragStart={() => setDrag(r)} onDragEnd={() => { setDrag(null); setOver('') }}>
                    <div className="k-no mono">{r.caseNo}{!r.isLegacy && <span className="chip new">新</span>}</div>
                    <div className="k-name">{r.clientCompany}</div>
                    <div className="k-meta">{r.contactName}｜{r.owner}</div>
                    <div className="k-tags"><StatusChip status={r.status} /><Tags r={r} /></div>
                    {r.latestQuote && <div className="k-quote">{r.latestQuote}</div>}
                  </a>
                ))}
                {items.length === 0 && <div className="lane-empty">拖曳案件到這裡</div>}
              </div>
            </section>
          )
        })}
      </div>
      <p className="muted small">拖曳卡片到右邊一欄就是進入下一階段，缺資料或報價未核准時系統會擋下並說明原因。</p>
    </>
  )
}

/* ---------- 表格視圖 ---------- */
type ColKey = 'caseNo' | 'clientCompany' | 'contactName' | 'owner' | 'stage' | 'status' | 'alerts' | 'latestQuote' | 'createdOn'
const COLS: { key: ColKey; label: string }[] = [
  { key: 'caseNo', label: '案件編號' }, { key: 'clientCompany', label: '客戶' }, { key: 'contactName', label: '窗口' }, { key: 'owner', label: '負責業務' },
  { key: 'stage', label: '階段' }, { key: 'status', label: '狀態' }, { key: 'alerts', label: '提醒' }, { key: 'latestQuote', label: '最新報價' }, { key: 'createdOn', label: '建立' },
]
const sortVal = (r: CaseListItem, k: ColKey): string | number =>
  k === 'alerts' ? r.missingCount + r.conflictCount + r.alertCount : k === 'stage' ? STAGES.indexOf(r.stage) : (r[k] ?? '') as string

function TableView({ rows }: { rows: CaseListItem[] }) {
  const [q, setQ] = useState('')
  const [status, setStatus] = useState('')
  const [stage, setStage] = useState('')
  const [owner, setOwner] = useState('')
  const [sort, setSort] = useState<{ key: ColKey; dir: 1 | -1 }>(() => store.get('table.sort', { key: 'createdOn' as ColKey, dir: -1 as const }))
  const [hidden, setHidden] = useState<ColKey[]>(() => store.get('table.hidden', [] as ColKey[]))
  useEffect(() => store.set('table.sort', sort), [sort])
  useEffect(() => store.set('table.hidden', hidden), [hidden])

  const owners = useMemo(() => [...new Set(rows.map(r => r.owner))].sort(), [rows])
  const shown = useMemo(() => {
    const t = q.trim().toLowerCase()
    return rows
      .filter(r => (!status || r.status === status) && (!stage || r.stage === stage) && (!owner || r.owner === owner)
        && (!t || [r.caseNo, r.clientCompany, r.contactName, r.owner].some(x => x.toLowerCase().includes(t))))
      .sort((a, b) => {
        const x = sortVal(a, sort.key), y = sortVal(b, sort.key)
        return (x < y ? -1 : x > y ? 1 : 0) * sort.dir || a.caseNo.localeCompare(b.caseNo)
      })
  }, [rows, q, status, stage, owner, sort])
  const cols = COLS.filter(c => !hidden.includes(c.key))
  const filtered = q || status || stage || owner

  const cell = (r: CaseListItem, k: ColKey) => {
    switch (k) {
      case 'caseNo': return <span className="mono">{r.caseNo}{!r.isLegacy && <span className="chip new">新</span>}</span>
      case 'status': return <StatusChip status={r.status} />
      case 'alerts': return <Tags r={r} />
      case 'latestQuote': return <span className="small">{r.latestQuote ?? ''}</span>
      case 'createdOn': return <span className="small">{r.createdOn}</span>
      default: return r[k]
    }
  }

  return (
    <>
      <div className="filters">
        <input type="search" placeholder="搜尋客戶、窗口、案件編號" value={q} onChange={e => setQ(e.target.value)} aria-label="搜尋" />
        <select value={status} onChange={e => setStatus(e.target.value)} aria-label="狀態"><option value="">全部狀態</option>{['待補資料', '線索', '進行中', '已成交', '未成交結案'].map(s => <option key={s}>{s}</option>)}</select>
        <select value={stage} onChange={e => setStage(e.target.value)} aria-label="階段"><option value="">全部階段</option>{STAGES.map(s => <option key={s}>{s}</option>)}</select>
        <select value={owner} onChange={e => setOwner(e.target.value)} aria-label="負責業務"><option value="">全部業務</option>{owners.map(s => <option key={s}>{s}</option>)}</select>
        {filtered && <button className="link" onClick={() => { setQ(''); setStatus(''); setStage(''); setOwner('') }}>清除篩選</button>}
        <details className="colpick"><summary>顯示欄位</summary>
          <div>{COLS.map(c => <label key={c.key}><input type="checkbox" checked={!hidden.includes(c.key)} onChange={e => setHidden(e.target.checked ? hidden.filter(h => h !== c.key) : [...hidden, c.key])} />{c.label}</label>)}</div>
        </details>
        <span className="muted small">{shown.length} / {rows.length} 件</span>
      </div>
      {shown.length === 0 ? <div className="empty">沒有符合的案件。<button className="link" onClick={() => { setQ(''); setStatus(''); setStage(''); setOwner('') }}>清除篩選</button></div> : <>
        <table className="grid desk">
          <thead><tr>{cols.map(c => (
            <th key={c.key} aria-sort={sort.key === c.key ? (sort.dir === 1 ? 'ascending' : 'descending') : 'none'}>
              <button className="sorter" onClick={() => setSort(s => ({ key: c.key, dir: s.key === c.key ? (s.dir === 1 ? -1 : 1) : 1 }))}>
                {c.label}<span className="arrow">{sort.key === c.key ? (sort.dir === 1 ? '▲' : '▼') : ''}</span>
              </button>
            </th>))}</tr></thead>
          <tbody>{shown.map(r => (
            <tr key={r.id} onClick={() => (location.hash = `#/cases/${r.id}`)} className="clickable">{cols.map(c => <td key={c.key}>{cell(r, c.key)}</td>)}</tr>
          ))}</tbody>
        </table>
        <div className="case-cards">
          {shown.map(r => (
            <a key={r.id} className={`case-card st-${r.status}`} href={`#/cases/${r.id}`}>
              <div className="cc-top"><span className="mono">{r.caseNo}{!r.isLegacy && <span className="chip new">新</span>}</span><StatusChip status={r.status} /></div>
              <div className="cc-name">{r.clientCompany}</div>
              <div className="cc-meta">{r.contactName}｜{r.owner}｜{r.stage}</div>
              <div className="cc-tags"><Tags r={r} />{r.latestQuote && <span className="small muted">{r.latestQuote}</span>}</div>
            </a>
          ))}
        </div>
      </>}
    </>
  )
}

export default function CaseList({ meta, user }: { meta: Meta; user: User }) {
  const [rows, setRows] = useState<CaseListItem[]>([])
  const [company, setCompany] = useState('')
  const [onlyNew, setOnlyNew] = useState(false)
  const [view, setView] = useState<'board' | 'table'>(() => store.get('cases.view', 'board' as const))
  const [err, setErr] = useState('')
  useEffect(() => store.set('cases.view', view), [view])

  const load = useCallback(() => { api<CaseListItem[]>('/cases').then(setRows).catch(e => setErr(e.message)) }, [])
  useEffect(() => { load() }, [load])

  const shown = useMemo(() => rows.filter(r => (!company || r.companyCode === company) && (!onlyNew || !r.isLegacy)), [rows, company, onlyNew])

  return (
    <div>
      <div className="toolbar">
        <h2>案件</h2>
        <div className="seg" role="tablist" aria-label="檢視方式">
          <button role="tab" aria-selected={view === 'board'} className={view === 'board' ? 'on' : ''} onClick={() => setView('board')}>看板</button>
          <button role="tab" aria-selected={view === 'table'} className={view === 'table' ? 'on' : ''} onClick={() => setView('table')}>表格</button>
        </div>
        {user.role === 'Admin' && (
          <select value={company} onChange={e => setCompany(e.target.value)} aria-label="試用客戶">
            <option value="">全部試用客戶</option>
            {meta.companies.map(c => <option key={c.code} value={c.code}>{c.name}（{c.industry}）</option>)}
          </select>
        )}
        <label className="inline"><input type="checkbox" checked={onlyNew} onChange={e => setOnlyNew(e.target.checked)} /> 只看今天整理的新案</label>
      </div>
      {err && <div className="error">{err}</div>}
      {view === 'board' ? <Board rows={shown} onMoved={load} /> : <TableView rows={shown} />}
    </div>
  )
}
