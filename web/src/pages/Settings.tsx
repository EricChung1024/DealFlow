import { useEffect, useState } from 'react'
import { api, pct, money, type Meta, type User } from '../api'

interface FieldDef { code: string; name: string; dimension: string; type: string; unit: string; options: string[]; required: boolean; leadElement: string; note: string }
interface FormulaRow { code: string; name: string; category: string; formula: string }
interface Industry {
  name: string; fileName: string; fields: FieldDef[]; parameters: Record<string, number>; parameterNames: Record<string, string>
  derived: FormulaRow[]; items: FormulaRow[]; scope: { item: string; condition: string; whenTrue: string; whenFalse: string }[]; reminders: Record<string, number>
}

export default function Settings({ meta, user, onReset }: { meta: Meta; user: User; onReset: () => void }) {
  const [file, setFile] = useState(meta.industryFiles[0] ?? '')
  const [ind, setInd] = useState<Industry | null>(null)
  const [msg, setMsg] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => { if (file) api<Industry>(`/meta/industry/${encodeURIComponent(file)}`).then(setInd).catch(e => setMsg(e.message)) }, [file])

  async function reset() {
    if (!confirm('清空資料庫，重新匯入設定檔、舊追蹤表與素材？（展示用）')) return
    setBusy(true)
    try { const r = await api<Record<string, number>>('/admin/reset-import', { method: 'POST' }); setMsg('重新匯入完成：' + JSON.stringify(r)); onReset() }
    catch (e) { setMsg((e as Error).message) } finally { setBusy(false) }
  }

  const r = meta.rules
  return (
    <div>
      <div className="toolbar"><h2>設定與規則</h2></div>
      {msg && <div className="notice">{msg}</div>}
      <div className="cols">
        <div className="col-main">
          <section className="card">
            <h3>產業設定檔</h3>
            <p className="small muted">換產業只要換這個 Excel：需求單欄位、報價公式、範圍條款、提醒天數都從這裡讀，程式不用改。</p>
            <select value={file} onChange={e => setFile(e.target.value)}>{meta.industryFiles.map(f => <option key={f}>{f}</option>)}</select>
            {ind && <>
              <h4>需求單欄位（{ind.fields.length}）</h4>
              <table className="grid small"><thead><tr><th>代碼</th><th>名稱</th><th>面向</th><th>型態</th><th>必填</th><th>三要素</th><th>說明</th></tr></thead>
                <tbody>{ind.fields.map(f => <tr key={f.code}><td className="mono">{f.code}</td><td>{f.name}</td><td>{f.dimension}</td><td>{f.type}{f.unit && `（${f.unit}）`}</td><td>{f.required ? '是' : ''}</td><td>{f.leadElement}</td><td>{f.note}</td></tr>)}</tbody></table>
              <h4>計價參數</h4>
              <table className="grid small"><tbody>{Object.entries(ind.parameters).map(([k, v]) => <tr key={k}><td className="mono">{k}</td><td>{ind.parameterNames[k]}</td><td className="num">{money(v)}</td></tr>)}</tbody></table>
              <h4>公式</h4>
              <table className="grid small"><tbody>{[...ind.derived, ...ind.items].map(x => <tr key={x.code}><td className="mono">{x.code}</td><td>{x.name}</td><td>{x.category}</td><td className="mono">{x.formula}</td></tr>)}</tbody></table>
              <h4>範圍條款</h4>
              <table className="grid small"><tbody>{ind.scope.map((s, i) => <tr key={i}><td>{s.item}</td><td className="mono">{s.condition}</td><td>{s.whenTrue}</td><td>{s.whenFalse}</td></tr>)}</tbody></table>
              <h4>提醒天數</h4>
              <div className="small">{Object.entries(ind.reminders).map(([k, v]) => `${k} = ${v}`).join('　')}</div>
            </>}
          </section>
        </div>
        <div className="col-side">
          <section className="card">
            <h3>公司規則（公司規則.xlsx）</h3>
            <div className="small row-line">每份報價都要業務主管核准</div>
            <div className="small row-line">毛利率低於 {pct(r.gmMarginBelow)} 或含稅總價達 {money(r.gmTotalAtLeast)} → 再加總經理核准</div>
            <div className="small row-line">營業稅 {pct(r.taxRate)}</div>
            <div className="small row-line">資料打架時優先序：{Object.entries(r.sourcePriority).sort((a, b) => a[1] - b[1]).map(x => x[0]).join(' ＞ ')}（業務猜測不採用）</div>
            <div className="small row-line">國定假日：{r.holidays.join('、')}</div>
          </section>
          <section className="card">
            <h3>系統狀態</h3>
            <div className="small row-line">AI 整理方式：{meta.extractor}</div>
            <div className="small row-line">寄信：{meta.mailConfigured ? `已設定，寄到 ${meta.testInbox}` : '尚未設定'}</div>
            <div className="small row-line">試用客戶：{meta.companies.map(c => `${c.name}（${c.configFile}）`).join('、')}</div>
          </section>
          {user.role === 'Admin' && (
            <section className="card">
              <h3>管理</h3>
              <button className="danger-outline" disabled={busy} onClick={reset}>{busy ? '匯入中…' : '重新匯入全部資料'}</button>
            </section>
          )}
        </div>
      </div>
    </div>
  )
}
