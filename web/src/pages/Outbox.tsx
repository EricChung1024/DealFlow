import { useEffect, useState } from 'react'
import { api, type Meta, type OutboxMail } from '../api'

export default function Outbox({ meta }: { meta: Meta }) {
  const [mails, setMails] = useState<OutboxMail[]>([])
  const [open, setOpen] = useState<number | null>(null)
  const [msg, setMsg] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null)
  const [busy, setBusy] = useState(false)
  const load = () => api<OutboxMail[]>('/outbox').then(setMails).catch(e => setMsg({ kind: 'error', text: e.message }))
  useEffect(() => { load() }, [])

  async function send(m: OutboxMail) {
    if (!confirm(`確定寄出「${m.subject}」？\n實際會寄到測試信箱：${meta.testInbox}`)) return
    setBusy(true); setMsg(null)
    try { await api(`/outbox/${m.id}/send`, { method: 'POST' }); setMsg({ kind: 'ok', text: '已寄出' }) }
    catch (e) { setMsg({ kind: 'error', text: (e as Error).message }) }
    finally { setBusy(false); load() }
  }
  const name = (code: string) => meta.companies.find(c => c.code === code)?.name ?? code

  return (
    <div>
      <div className="toolbar"><h2>寄件匣</h2></div>
      <div className={meta.mailConfigured ? 'notice' : 'warnbox'}>
        {meta.mailConfigured
          ? <>寄信已設定。系統一律寄到測試信箱 <b>{meta.testInbox}</b>，信件開頭會註明原本的收件人。</>
          : <>還沒設定寄信帳號，信件先放在這裡等確認（可先檢查內容）。設定好環境變數後才能按「寄出」。</>}
      </div>
      {msg && <div className={msg.kind === 'ok' ? 'notice' : 'error'}>{msg.text}</div>}
      <table className="grid">
        <thead><tr><th>類型</th><th>客戶</th><th>主旨</th><th>原收件人</th><th>附件</th><th>狀態</th><th></th></tr></thead>
        <tbody>
          {mails.map(m => (
            <>
              <tr key={m.id} className="clickable" onClick={() => setOpen(open === m.id ? null : m.id)}>
                <td><span className="chip">{m.kind}</span></td>
                <td>{name(m.companyCode)}</td>
                <td>{m.subject}</td>
                <td className="small">{m.originalTo}{m.originalCc && <div className="muted">副本 {m.originalCc}</div>}</td>
                <td className="small">{m.attachmentPath ? m.attachmentPath.split('/').pop() : ''}</td>
                <td><span className={`chip ${m.status === '已寄出' ? 'ok' : m.status === '寄送失敗' ? 'danger' : 'warn'}`}>{m.status}</span>
                  {m.sentAt && <div className="small muted">{m.sentAt.slice(0, 16).replace('T', ' ')}</div>}</td>
                <td onClick={e => e.stopPropagation()}>
                  {m.status !== '已寄出' && <button className="primary small" disabled={busy || !meta.mailConfigured} onClick={() => send(m)}>寄出</button>}
                </td>
              </tr>
              {open === m.id && (
                <tr key={m.id + '-b'}><td colSpan={7}>
                  {m.error && <div className="error">{m.error}</div>}
                  {m.kind === '週報' ? <div className="mailbody" dangerouslySetInnerHTML={{ __html: m.body }} /> : <pre className="mailbody">{m.body}</pre>}
                </td></tr>
              )}
            </>
          ))}
        </tbody>
      </table>
    </div>
  )
}
