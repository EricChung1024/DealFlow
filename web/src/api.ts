// 後端 API 的型別與呼叫方式

export interface User { id: number; email: string; displayName: string; role: string; companyCode: string | null; title: string | null }

export interface CaseListItem {
  id: number; caseNo: string; companyCode: string; clientCompany: string; contactName: string; owner: string
  stage: string; status: string; createdOn: string; firstContactOn: string | null; isLegacy: boolean
  missingCount: number; conflictCount: number; alertCount: number; latestQuote: string | null
}

export interface Field {
  code: string; name: string; dimension: string; type: string; unit: string; options: string[]; required: boolean
  leadElement: string; note: string; value: string | null; display: string; isFuzzy: boolean; source: string; quote: string; editedBySales: boolean
}

export interface PricedItem { code: string; name: string; category: string; amount: number; description: string }
export interface Approval { level: string; approverName: string; at: string; priceAtApproval: number; stillValid: boolean }
export interface Quote {
  id: number; quoteNo: string; quoteDate: string; validUntil: string; status: string; isLegacy: boolean
  price: number; suggestedPrice: number; floorPrice: number; cost: number; management: number; margin: number; taxIncluded: number
  isManualPrice: boolean; budgetHint: string; requiredApprovals: string[]; approvals: Approval[]; items: PricedItem[]
  scope: { included: string[]; excluded: string[] }; sentOn: string | null; legacyApproval: string; approvalReasons: string[]
}
export interface Conflict { id: number; fieldCode: string; chosenValue: string; chosenSource: string; otherValue: string; otherSource: string; reason: string }
export interface Flag { id: number; type: string; message: string; sourceFile: string; resolved: boolean }
export interface History { id: number; fromStage: string; toStage: string; fromStatus: string; toStatus: string; by: string; at: string; note: string }
export interface FollowUp { id: number; sentOn: string; repliedOn: string | null; due: string; state: string; isLegacy: boolean }
export interface Source { id: number; fileName: string; kind: string; date: string; salesName: string; ignoredReason: string | null }

export interface CaseDetail {
  summary: CaseListItem; contactEmail: string; contactPhone: string; industry: string; requirementConfirmed: boolean
  requirementConfirmedBy: string | null; scopeConfirmedByClient: boolean; lostReason: string | null; remarks: string
  fields: Field[]; missingFields: string[]; missingLeadElements: string[]; conflicts: Conflict[]; flags: Flag[]
  history: History[]; followUps: FollowUp[]; quotes: Quote[]; sources: Source[]; advanceBlockers: string[]; nextStage: string | null
}

export interface OutboxMail {
  id: number; kind: string; companyCode: string; caseId: number | null; quoteId: number | null; originalTo: string; originalCc: string
  subject: string; body: string; attachmentPath: string | null; status: string; actualTo: string | null; createdAt: string; sentAt: string | null; error: string | null
}

export interface Meta {
  today: string; companies: { code: string; name: string; industry: string; configFile: string }[]
  industryFiles: string[]; mailConfigured: boolean; testInbox: string | null; extractor: string
  rules: { gmMarginBelow: number; gmTotalAtLeast: number; taxRate: number; sourcePriority: Record<string, number>; holidays: string[] }
}

// 前端和後端分開部署時（例如 Vercel + Render），用 VITE_API_BASE 指到後端網址；同一個網址時留空
const BASE = (import.meta.env.VITE_API_BASE ?? '').replace(/\/$/, '')

let token = localStorage.getItem('dealflow.token') ?? ''
export const setToken = (t: string) => { token = t; if (t) localStorage.setItem('dealflow.token', t); else localStorage.removeItem('dealflow.token') }
export const hasToken = () => token.length > 0

export async function api<T>(path: string, init?: { method?: string; body?: unknown }): Promise<T> {
  const res = await fetch(BASE + '/api' + path, {
    method: init?.method ?? 'GET',
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) },
    body: init?.body === undefined ? undefined : JSON.stringify(init.body),
  })
  if (res.status === 401) { setToken(''); throw new Error('請重新登入') }
  const text = await res.text()
  const data = text ? JSON.parse(text) : null
  if (!res.ok) throw new Error(data?.message ?? `錯誤 ${res.status}`)
  return data as T
}

export async function download(path: string, fileName: string) {
  const res = await fetch(BASE + '/api' + path, { headers: { Authorization: 'Bearer ' + token } })
  if (!res.ok) throw new Error('下載失敗')
  const blob = await res.blob()
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob); a.download = fileName; a.click()
  URL.revokeObjectURL(a.href)
}

export const money = (n: number) => n.toLocaleString('zh-TW')
export const pct = (n: number) => (n * 100).toFixed(1) + '%'

export interface Dashboard {
  today: string
  kpi: { open: number; newThisWeek: number; winRate: number | null; won: number; lost: number; quotedAmount: number; overdue: number; pendingApproval: number; incomplete: number }
  stages: { stage: string; count: number }[]
  statuses: { status: string; count: number }[]
  sales: { name: string; open: number; won: number; lost: number; quoted: number }[]
  trend: { week: string; count: number; amount: number }[]
  overdue: { caseId: number; caseNo: string; clientCompany: string; owner: string; due: string; state: string }[]
  expiring: { caseId: number; caseNo: string; clientCompany: string; owner: string; quoteNo: string; validUntil: string; price: number; expired: boolean }[]
  pending: { caseId: number; caseNo: string; clientCompany: string; quoteNo: string; price: number }[]
}
