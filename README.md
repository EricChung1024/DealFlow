# DealFlow：業務案件管理與報價自動化

企業解題第二題（千早數位；試用客戶：聆悅客服管理、霓汐活動製作、木七空間設計）。
和第一題 Fit360 **完全分開**，不共用程式與資料庫。

## 它做什麼
素材（信、錄音逐字稿、筆記）→ 整理成需求單（每個值附出處）→ 缺資料自動擬追問信 → 依產業設定檔公式算報價 → 主管／總經理核准 → 產生 Word 報價單 → 寄出 → 追蹤 → 每週主管週報。
**所有對外動作（寄信、核准、確認需求單）都要人按。**

## 工具選擇理由
| 選擇 | 為什麼 |
|---|---|
| C# ASP.NET Core 8 + EF Core | 專案指定技術；分層（Domain／Application／Infrastructure／Api）與 DTO，規則都在 Application、有單元測試 |
| React + TypeScript（Vite） | 專案指定；不用額外 UI／路由套件，維護簡單 |
| PostgreSQL（Supabase） | 專案指定；Supabase 免費、有備份與介面可直接看資料 |
| Excel 設定檔 | 業務／管理者本來就會用 Excel；欄位、公式、範圍條款、提醒天數都在檔案裡，**換產業只換檔案** |
| 自寫公式解譯器 | 試算說明的公式語法固定，不用 eval，安全、可測試 |
| DocumentFormat.OpenXml | 直接套公司的 Word 報價單範本 |
| MailKit（SMTP） | 寄信與留存；一律寄到測試信箱 |

## 誰用、誰維護
- **業務**：看案件、確認需求單、寄追問信與報價單。
- **業務主管／總經理**：核准報價、看週報。
- **系統管理員（千早數位）**：維護 `data/config/*.xlsx`（產業設定檔、公司規則）與 `data/clients/試用客戶設定.xlsx`（人員）。不需改程式。

## 本機執行
```bash
# 1) 資料庫：本機 PostgreSQL（或 Supabase 連線字串）
export ConnectionStrings__Default="Host=localhost;Database=dealflow;Username=dealflow;Password=dealflow_dev"
export Jwt__Key="至少32字的亂數"
scripts/dev-api.sh            # http://localhost:5076，第一次啟動會自動匯入資料
cd web && npm ci && npm run build   # 前端放進 API 的 wwwroot，同一網址就能用
python3 scripts/run_today.py  # 一鍵跑完 10/14 全部新案（核准為模擬）
dotnet test                   # 規則單元測試
```
展示帳號密碼預設 `demo1234`（假資料）。

## 部署（兩題同一套）
| 層 | 平台 | 做法 |
|---|---|---|
| 資料庫 | Supabase | 用 **Session pooler** 連線字串填 `ConnectionStrings__Default` |
| 後端（含前端畫面） | Render（Docker） | 連 GitHub 後用 `render.yaml`，在後台填金鑰環境變數 |
| 前端（可選，分開部署） | Vercel | Root 設 `web`，環境變數 `VITE_API_BASE=後端網址`，後端 `Cors__Origins` 填前端網址 |

最簡單的展示：只部署 Render 一個服務（前端已包在裡面）。環境變數範例見 `.env.example`；**金鑰只放平台環境變數，不進程式庫**。
Render 免費方案閒置會休眠，現場展示前先打開一次網址喚醒。

## 目前的限制與推測
- AI 整理：目前讀事先整理好的結果（`data/extracted/`），介面已抽象成 `IExtractor`，接 Claude API 只需新增一個實作與 API 金鑰。
- 展示用的核准是由腳本模擬；實際使用由主管／總經理帳號在畫面上核准。
- 規則推測清單見 `docs/痛點分析與規則.md`。
