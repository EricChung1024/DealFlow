// 流程圖：標出哪些步驟要「人」確認
const steps: { who: 'sys' | 'human'; title: string; text: string }[] = [
  { who: 'sys', title: '1. 收素材', text: '讀進業務信箱的信、會議錄音逐字稿、業務筆記。自動排除電子報、自動回覆、重複轉寄。' },
  { who: 'sys', title: '2. AI 整理需求單', text: '依該產業設定檔的欄位抽出資料，每個值都記下出處與原文。模糊說法標「約」。' },
  { who: 'sys', title: '3. 合併與比對', text: '同一個窗口／公司的素材併成一案。資料打架時照「信 ＞ 錄音 ＞ 筆記」，同類取最新，業務猜測不採用。' },
  { who: 'human', title: '4. 業務檢查可疑處', text: '要求打折、略過核准等可疑內容、窗口換人、資料打架，系統只標出來，由業務判斷。' },
  { who: 'sys', title: '5. 缺資料就擬追問信', text: '缺窗口、啟動時間、預算或必填欄位 → 自動擬好追問信放寄件匣；沒有信箱就提醒打電話。' },
  { who: 'human', title: '6. 業務按寄出追問信', text: '信不會自己寄出。業務看過內容按「寄出」。3 個工作天沒回覆就列入逾期。' },
  { who: 'human', title: '7. 業務確認需求單', text: '資料齊了，業務確認 AI 整理的內容沒錯，案件從「可行性評估」進入「提案」。' },
  { who: 'sys', title: '8. 依公式算報價', text: '照設定檔公式算成本、管理費、建議價與底價，並和客戶預算比對給議價提示。' },
  { who: 'human', title: '9. 主管／總經理核准', text: '每份報價都要業務主管核准；毛利率低於 15% 或含稅總價 200 萬以上再加總經理。改價後原核准自動作廢。' },
  { who: 'sys', title: '10. 產生報價單', text: '照範本產生 Word 報價單，自動檢查不能出現成本、毛利、底價或其他客戶名字。' },
  { who: 'human', title: '11. 業務按寄出報價單', text: '寄出前再檢查一次核准是否有效、收件人是不是這案的窗口。' },
  { who: 'sys', title: '12. 追蹤與週報', text: '報價快到期提醒、追問逾期提醒；每週產生業務主管週報。' },
]

export default function Flow() {
  return (
    <div>
      <div className="toolbar"><h2>流程圖</h2>
        <span className="legend"><span className="box sys" />系統自動　<span className="box human" />要人確認</span></div>
      <div className="flow">
        {steps.map((s, i) => (
          <div key={i} className="flow-item">
            <div className={`flow-step ${s.who}`}>
              <div className="flow-title">{s.title}{s.who === 'human' && <span className="chip warn tiny">人確認</span>}</div>
              <div className="small">{s.text}</div>
            </div>
            {i < steps.length - 1 && <div className="arrow">↓</div>}
          </div>
        ))}
      </div>
    </div>
  )
}
