import { useEffect, useState } from 'react'
import { api, setToken, type User } from '../api'

export default function Login({ onLogin }: { onLogin: () => void }) {
  const [users, setUsers] = useState<User[]>([])
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('demo1234')
  const [err, setErr] = useState('')

  useEffect(() => { api<User[]>('/auth/demo-users').then(setUsers).catch(() => setUsers([])) }, [])

  async function submit(e: React.FormEvent) {
    e.preventDefault(); setErr('')
    try {
      const r = await api<{ token: string }>('/auth/login', { method: 'POST', body: { email, password } })
      setToken(r.token); onLogin()
    } catch (ex) { setErr((ex as Error).message) }
  }

  const groups = Object.entries(users.reduce<Record<string, User[]>>((g, u) => { (g[u.companyCode ?? '千早數位'] ??= []).push(u); return g }, {}))
  return (
    <div className="login">
      <form onSubmit={submit} className="card">
        <h2>業務案件系統</h2>
        <p className="muted">展示用：選一個身分登入（業務、業務主管、總經理看到與能做的事不同）</p>
        <label>帳號
          <select value={email} onChange={e => setEmail(e.target.value)} required>
            <option value="">請選擇</option>
            {groups.map(([g, us]) => (
              <optgroup key={g} label={g}>{us.map(u => <option key={u.id} value={u.email}>{u.displayName}｜{u.email}</option>)}</optgroup>
            ))}
          </select>
        </label>
        <label>密碼<input type="password" value={password} onChange={e => setPassword(e.target.value)} /></label>
        {err && <div className="error">{err}</div>}
        <button className="primary" type="submit">登入</button>
      </form>
    </div>
  )
}
