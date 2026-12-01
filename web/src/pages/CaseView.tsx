import { useCallback, useEffect, useState } from 'react'
import { api, download, money, pct, type CaseDetail, type Field, type Quote, type User } from '../api'
import { StatusChip } from './CaseList'

const STAGES = ['可行性評估', '提案', '範圍確認', '議價', '簽約']

export default function CaseView({ id, user }: { id: number; user: User }) {
  const [c, setC] = useState<CaseDetail | null>(null)
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => api<CaseDetail>(`/cases/${id}`).then(setC).catch(e => setMsg({ kind: 'error', text: e.message })), [id])
  useEffect(() => { load() }, [load])

  async function act(fn: () => Promise<unknown>, okText: string) {
    setBusy(true); setMsg(null)
    try { await fn(); await load(); setMsg({ kind: 'ok', text: okText }) }
    catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
    finally { setBusy(false) }
  }

  if (!c) return <div className="muted">{msg?.text ?? '載入中…'}</div>
  const s = c.summary
  const isStaff = !!user.companyCode
  const closed = ['已成交', '未成交結案'].includes(s.status)
  const dims = [...new Set(c.fields.map(f => f.dimension))]
  const fieldName = (code: string) => c.fields.find(f => f.code === code)?.name ?? code

  return (
    <div>
      <a href="#/cases" className="back">← 回案件列表</a>
      <div className="case-head">
        <div>
          <h2>{s.clientCompany} <StatusChip status={s.status} /></h2>
          <div className="muted">{s.caseNo}｜{c.industry}｜負責業務 {s.owner}｜窗口 {s.contactName} {c.contactEmail || '（沒有信箱）'} {c.contactPhone}</div>
        </div>
        <div className="steps">
          {STAGES.map(st => <span key={st} className={`step ${st === s.stage ? 'cur' : STAGES.indexOf(st) < STAGES.indexOf(s.stage) ? 'past' : ''}`}>{st}</span>)}
        </div>
      </div>
      {msg && <div className={msg.kind === 'ok' ? 'notice' : 'error'}>{msg.text}</div>}

      {/* 下一步 */}
      {!closed && (
        <div className="card actions">
          <b>下一步</b>
          {s.stage === '可行性評估' && !c.requirementConfirmed && (
            <button className="primary" disabled={busy || c.missingFields.length > 0 || !isStaff}
              title={!isStaff ? '要用業務帳號確認' : ''}
              onClick={() => act(() => api(`/cases/${id}/confirm`, { method: 'POST' }), '需求單已確認')}>確認需求單（AI 整理的內容我看過了）</button>
          )}
          {c.nextStage && s.stage !== '議價' && (
            <button disabled={busy || c.advanceBlockers.length > 0} onClick={() => act(() => api(`/cases/${id}/advance`, { method: 'POST' }), `已進入「${c.nextStage}」`)}>
              進入「{c.nextStage}」
            </button>
          )}
          {s.stage === '提案' && !c.quotes.some(q => q.status !== '已作廢') && (
            <button disabled={busy} onClick={() => act(() => api(`/quotes/case/${id}`, { method: 'POST' }), '已依公式產生報價草稿，等待核准')}>依公式產生報價</button>
          )}
          {s.stage === '範圍確認' && !c.scopeConfirmedByClient && (
            <button disabled={busy} onClick={() => act(() => api(`/cases/${id}/scope-confirmed`, { method: 'POST' }), '已標記客戶確認範圍')}>客戶已確認範圍</button>
          )}
          {s.stage === '議價' && <button className="primary" disabled={busy} onClick={() => act(() => api(`/cases/${id}/won`, { method: 'POST' }), '已成交，進入簽約')}>標記成交</button>}
          <button className="danger-outline" disabled={busy} onClick={() => {
            const reason = prompt('未成交原因？')
            if (reason) act(() => api(`/cases/${id}/lost`, { method: 'POST', body: { reason } }), '已結案（未成交）')
          }}>結案（未成交）</button>
          {c.advanceBlockers.length > 0 && <div className="blockers">還不能往下走：{c.advanceBlockers.join('；')}</div>}
        </div>
      )}
      {closed && c.lostReason && <div className="card">未成交原因：{c.lostReason}</div>}

      <div className="cols">
        <div className="col-main">
          {/* 需求單 */}
          <section className="card">
            <h3>需求單 {c.requirementConfirmed ? <span className="chip ok">已由 {c.requirementConfirmedBy} 確認</span> : <span className="chip warn">AI 草稿，待業務確認</span>}</h3>
            {c.missingFields.length > 0 && <div className="warnbox">缺少：{c.missingFields.join('、')}{c.missingLeadElements.length > 0 && `（線索三要素缺：${c.missingLeadElements.join('、')}）`}</div>}
            {s.isLegacy && <div className="muted small">舊追蹤表匯入的案件，只有基本資料。</div>}
            {!s.isLegacy && dims.map(d => (
              <div key={d} className="dim">
                <div className="dim-title">{d}</div>
                {c.fields.filter(f => f.dimension === d).map(f => <FieldRow key={f.code} f={f} editable={!closed && s.stage === '可行性評估'}
                  onSave={v => act(() => api(`/cases/${id}/fields`, { method: 'PUT', body: { code: f.code, value: v } }), `已更新「${f.name}」`)} />)}
              </div>
            ))}
            {c.remarks && <div className="small muted">這案特別講的範圍：{c.remarks}</div>}
          </section>

          {/* 報價 */}
          {c.quotes.length > 0 && (
            <section className="card">
              <h3>報價</h3>
              {c.quotes.map(q => <QuoteCard key={q.id} q={q} user={user} busy={busy} act={act} />)}
            </section>
          )}
        </div>

        <div className="col-side">
          {c.flags.filter(f => !f.resolved).length > 0 && (
            <section className="card">
              <h3>提醒</h3>
              {c.flags.filter(f => !f.resolved).map(f => (
                <div key={f.id} className={`flag ${f.type === '可疑內容' ? 'danger' : f.type === '資料異常' ? 'warn' : ''}`}>
                  <b>{f.type}</b>　{f.message}<div className="small muted">{f.sourceFile}</div>
                  {isStaff && <button className="link small" onClick={() => act(() => api(`/cases/${id}/flags/${f.id}/resolve`, { method: 'POST' }), '已標記處理')}>標記已處理</button>}
                </div>
              ))}
            </section>
          )}
          {c.conflicts.length > 0 && (
            <section className="card">
              <h3>資料打架（{c.conflicts.length}）</h3>
              {c.conflicts.map(x => (
                <div key={x.id} className="conflict">
                  <b>{fieldName(x.fieldCode)}</b>：採用 <b>{x.chosenValue}</b>（{x.chosenSource}）<br />
                  另有 <s>{x.otherValue}</s>（{x.otherSource}）<div className="small muted">{x.reason}</div>
                </div>
              ))}
            </section>
          )}
          {c.followUps.length > 0 && (
            <section className="card">
              <h3>追問</h3>
              {c.followUps.map(f => (
                <div key={f.id} className="row-line">
                  {f.sentOn} 寄出｜到期 {f.due}｜<span className={`chip ${f.state === '逾期未回' ? 'danger' : f.state === '已回覆' ? 'ok' : 'warn'}`}>{f.state}</span>
                  {!f.repliedOn && isStaff && <button className="link small" onClick={() => act(() => api(`/cases/${id}/reply`, { method: 'POST', body: { followUpId: f.id, repliedOn: new Date().toISOString().slice(0, 10) } }), '已記錄客戶回覆')}>記錄已回覆</button>}
                </div>
              ))}
            </section>
          )}
          <Timeline c={c} />
        </div>
      </div>
    </div>
  )
}

type Ev = { at: string; kind: '素材' | '追問' | '報價' | '核准' | '階段'; title: string; detail?: string; muted?: boolean }

function buildEvents(c: CaseDetail): Ev[] {
  const ev: Ev[] = []
  for (const x of c.sources) ev.push({ at: x.date, kind: '素材', title: `${x.kind}：${x.fileName}`, detail: x.ignoredReason ?? (x.salesName ? `業務 ${x.salesName}` : undefined), muted: !!x.ignoredReason })
  for (const f of c.followUps) {
    ev.push({ at: f.sentOn, kind: '追問', title: f.isLegacy ? '追問（舊資料）' : '追問信寄出', detail: `到期 ${f.due}` })
    if (f.repliedOn) ev.push({ at: f.repliedOn, kind: '追問', title: '客戶已回覆' })
  }
  for (const q of c.quotes) {
    ev.push({ at: q.quoteDate, kind: '報價', title: `${q.quoteNo} 建立`, detail: `未稅 ${money(q.price)}` })
    for (const a of q.approvals) ev.push({ at: a.at, kind: '核准', title: `${a.approverName}（${a.level}）核准 ${q.quoteNo}`, detail: a.stillValid ? undefined : '改價後已失效', muted: !a.stillValid })
    if (q.sentOn) ev.push({ at: q.sentOn, kind: '報價', title: `${q.quoteNo} 寄給客戶` })
  }
  for (const h of c.history) {
    const move = h.fromStage !== h.toStage || h.fromStatus !== h.toStatus ? `${h.fromStage || '—'} → ${h.toStage}（${h.toStatus}）` : ''
    ev.push({ at: h.at, kind: '階段', title: [h.by, move].filter(Boolean).join('｜') || h.by, detail: h.note || undefined })
  }
  return ev.sort((x, y) => (x.at < y.at ? 1 : x.at > y.at ? -1 : 0))
}

function Timeline({ c }: { c: CaseDetail }) {
  const all = buildEvents(c)
  const kinds = ['素材', '追問', '報價', '核准', '階段'] as const
  const [on, setOn] = useState<string[]>([...kinds])
  const shown = all.filter(e => on.includes(e.kind))
  return (
    <section className="card">
      <h3>時間軸（{shown.length}）</h3>
      <div className="tl-filter">
        {kinds.map(k => <button key={k} className={`tl-chip k-${k} ${on.includes(k) ? 'on' : ''}`} aria-pressed={on.includes(k)}
          onClick={() => setOn(on.includes(k) ? on.filter(x => x !== k) : [...on, k])}>{k}</button>)}
      </div>
      {shown.length === 0 ? <div className="empty">這個篩選下沒有紀錄。</div> : (
        <ol className="timeline">
          {shown.map((e, i) => (
            <li key={i} className={`k-${e.kind} ${e.muted ? 'muted' : ''}`}>
              <span className="tl-date">{e.at.slice(0, 10).slice(5).replace('-', '/')}{e.at.length > 10 && <i>{e.at.slice(11, 16)}</i>}</span>
              <div><div className="tl-title">{e.title}</div>{e.detail && <div className="small muted">{e.detail}</div>}</div>
            </li>
          ))}
        </ol>
      )}
    </section>
  )
}

function FieldRow({ f, editable, onSave }: { f: Field; editable: boolean; onSave: (v: string) => void }) {
  const [editing, setEditing] = useState(false)
  const [v, setV] = useState(f.value ?? '')
  const missing = !f.value && (f.required || f.leadElement)
  return (
    <div className={`field ${missing ? 'missing' : ''}`}>
      <div className="fname">{f.name}{f.required && <span className="req">*</span>}{f.leadElement && <span className="chip tiny">三要素</span>}</div>
      {editing ? (
        <div className="fedit">
          {f.type === '是否' ? (
            <select value={v} onChange={e => setV(e.target.value)}><option value="">—</option><option value="1">是</option><option value="0">否</option></select>
          ) : f.options.length > 0 && f.type === '選項' ? (
            <select value={v} onChange={e => setV(e.target.value)}><option value="">—</option>{f.options.map(o => <option key={o}>{o}</option>)}</select>
          ) : (
            <input value={v} onChange={e => setV(e.target.value)} type={f.type === '日期' ? 'date' : 'text'} />
          )}
          <button className="primary small" onClick={() => { onSave(v); setEditing(false) }}>存</button>
          <button className="link small" onClick={() => setEditing(false)}>取消</button>
        </div>
      ) : (
        <div className="fval">
          {f.value ? <>{f.isFuzzy && <span className="chip warn tiny">約</span>}{f.display}</> : <span className="muted">{missing ? '缺' : '—'}</span>}
          {f.quote && <span className="quote" title={f.source}>「{f.quote}」</span>}
          {f.source && <span className="src">{f.source}</span>}
          {editable && <button className="link small" onClick={() => { setV(f.value ?? ''); setEditing(true) }}>修改</button>}
        </div>
      )}
    </div>
  )
}

function QuoteCard({ q, user, busy, act }: { q: Quote; user: User; busy: boolean; act: (fn: () => Promise<unknown>, ok: string) => void }) {
  const [price, setPrice] = useState(String(q.price))
  const canApprove = (level: string) => user.title === level && q.requiredApprovals.includes(level) && !q.approvals.some(a => a.level === level && a.stillValid)
  if (q.isLegacy) return (
    <div className="quote-card legacy">
      <b>{q.quoteNo}</b>（舊資料）｜未稅 {money(q.price)}｜毛利率 {pct(q.margin)}｜{q.status}{q.sentOn && `（${q.sentOn} 寄出）`}｜核准：{q.legacyApproval || '無紀錄'}
    </div>
  )
  return (
    <div className={`quote-card ${q.status === '已作廢' ? 'legacy' : ''}`}>
      <div className="qhead"><b>{q.quoteNo}</b> <span className="chip">{q.status}</span> <span className="muted small">報價日 {q.quoteDate}｜有效至 {q.validUntil}</span></div>
      <div className="qgrid">
        <div><div className="muted small">報價（未稅）</div><div className="big">{money(q.price)}</div>{q.isManualPrice && <div className="small">業務改價（建議 {money(q.suggestedPrice)}）</div>}</div>
        <div><div className="muted small">含稅總價</div><div className="big">{money(q.taxIncluded)}</div></div>
        <div className="internal"><div className="muted small">內部｜公司底價</div><div className="big">{money(q.floorPrice)}</div></div>
        <div className="internal"><div className="muted small">內部｜毛利率</div><div className="big">{pct(q.margin)}</div></div>
      </div>
      <div className={`hint ${q.budgetHint.startsWith('預算低於') ? 'warnbox' : 'okbox'}`}>議價提示：{q.budgetHint}</div>
      <details>
        <summary>內部試算明細（成本 {money(q.cost)}＋管理費 {money(q.management)}；不會出現在報價單）</summary>
        <table className="grid small"><tbody>
          {q.items.map(i => <tr key={i.code}><td>{i.name}</td><td>{i.description}</td><td className="num">{money(i.amount)}</td></tr>)}
        </tbody></table>
      </details>
      <div className="small">包含：{q.scope.included.join('、')}<br />不包含：{q.scope.excluded.join('、')}</div>
      <div className="approvals">
        <b>核准</b>（{q.approvalReasons.join('；')}）
        {q.requiredApprovals.map(l => {
          const a = q.approvals.find(x => x.level === l && x.stillValid)
          return <div key={l}>{l}：{a ? <span className="chip ok">{a.approverName} 已核准</span> : <span className="chip warn">待核准</span>}
            {canApprove(l) && q.status !== '已寄出' && <button className="primary small" disabled={busy} onClick={() => act(() => api(`/quotes/${q.id}/approve`, { method: 'POST', body: { level: l } }), `${l}核准完成`)}>我核准</button>}
          </div>
        })}
      </div>
      {['待核准', '已核准'].includes(q.status) && user.companyCode && (
        <div className="reprice">
          改價（未稅）：<input value={price} onChange={e => setPrice(e.target.value.replace(/[^\d]/g, ''))} />
          <button disabled={busy} onClick={() => act(() => api(`/quotes/${q.id}/price`, { method: 'PUT', body: { price: Number(price) } }), '已改價，毛利與核准重新計算')}>重算</button>
          <span className="muted small">改價後原核准作廢、要重新核准</span>
        </div>
      )}
      <div className="qactions">
        {q.status === '已核准' && user.companyCode && (
          <button className="primary" disabled={busy} onClick={() => act(() => api(`/quotes/${q.id}/prepare-send`, { method: 'POST' }), '報價單已產生，請到寄件匣確認寄出')}>產生報價單並放入寄件匣</button>
        )}
        {['已核准', '已寄出'].includes(q.status) && (
          <button onClick={() => download(`/quotes/${q.id}/document`, `${q.quoteNo}.docx`).catch(e => alert(e.message))}>下載報價單 docx</button>
        )}
      </div>
    </div>
  )
}
