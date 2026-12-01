using System.Net;
using System.Text;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Config;
using DealFlow.Application.Rules;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Application.Services;

public record ReportCaseRow(string CaseNo, string Client, string Owner, string Stage, string Status, string Detail);
public record TodoItem(string Owner, string CaseNo, string Client, string Action, int Priority);

public class WeeklyReport
{
    public string CompanyCode { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string ManagerName { get; set; } = "";
    public string ManagerEmail { get; set; } = "";
    public List<ReportCaseRow> NewCases { get; set; } = new();
    public Dictionary<string, int> StageCounts { get; set; } = new();
    public int ClosedWon { get; set; }
    public int ClosedLost { get; set; }
    public List<ReportCaseRow> QuotesSent { get; set; } = new();
    public long QuotesSentAmount { get; set; }
    public List<ReportCaseRow> PendingApprovals { get; set; } = new();
    public List<ReportCaseRow> OverdueFollowups { get; set; } = new();
    public List<ReportCaseRow> ExpiringQuotes { get; set; } = new();
    public List<ReportCaseRow> Alerts { get; set; } = new();
    public List<TodoItem> Todos { get; set; } = new();
}

/// <summary>業務主管週報：最近 7 天（逐字稿 [07:18][07:37]）。一家一份，不混別家資料。</summary>
public class ReportService(IAppDbContext db, IConfigProvider config, IClock clock)
{
    public async Task<WeeklyReport> BuildAsync(string companyCode, DateOnly? to = null, CancellationToken ct = default)
    {
        var end = to ?? clock.Today;
        var start = end.AddDays(-6);
        var company = await db.TrialCompanies.FirstAsync(c => c.Code == companyCode, ct);
        var cfg = config.LoadIndustry(company.ConfigFile);
        var cal = new WorkdayCalendar(config.LoadRules().Holidays);
        var manager = await db.Staff.FirstOrDefaultAsync(s => s.CompanyCode == companyCode && s.Title == ApprovalLevels.Manager, ct);
        var all = await db.Cases.Where(c => c.CompanyCode == companyCode)
            .Include(c => c.Owner).Include(c => c.Fields).Include(c => c.Flags).Include(c => c.FollowUps)
            .Include(c => c.Quotes).ThenInclude(q => q.Approvals)
            .AsSplitQuery().OrderBy(c => c.CaseNo).ToListAsync(ct);
        var pendingMails = await db.Outbox.Where(m => m.CompanyCode == companyCode && m.Status != MailStatuses.Sent).ToListAsync(ct);

        var r = new WeeklyReport
        {
            CompanyCode = companyCode, CompanyName = company.Name, From = start, To = end,
            ManagerName = manager?.Name ?? "", ManagerEmail = manager?.Email ?? "",
        };
        string Owner(Case c) => c.Owner?.Name ?? "（未指派）";
        ReportCaseRow Row(Case c, string detail) => new(c.CaseNo, c.ClientCompany, Owner(c), c.Stage, c.Status, detail);

        foreach (var c in all.Where(c => c.CreatedOn >= start && c.CreatedOn <= end))
            r.NewCases.Add(Row(c, c.FirstContactOn is { } fc && fc < start ? $"首次接觸 {fc:MM/dd}，本週才建檔" : $"首次接觸 {c.FirstContactOn:MM/dd}"));

        var open = all.Where(c => c.Status is not (CaseStatuses.Won or CaseStatuses.Lost)).ToList();
        foreach (var s in Stages.Flow) r.StageCounts[s] = open.Count(c => c.Stage == s);
        r.ClosedWon = all.Count(c => c.Status == CaseStatuses.Won);
        r.ClosedLost = all.Count(c => c.Status == CaseStatuses.Lost);

        foreach (var c in all)
        {
            foreach (var q in c.Quotes.Where(q => q.SentOn >= start && q.SentOn <= end))
            {
                r.QuotesSent.Add(Row(c, $"{q.QuoteNo}｜{q.SentOn:MM/dd} 寄出｜未稅 {q.Price:N0}"));
                r.QuotesSentAmount += q.Price;
            }
            foreach (var q in c.Quotes.Where(q => q.Status == QuoteStatuses.PendingApproval))
            {
                var need = q.RequiredApprovals.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Where(l => !q.Approvals.Any(a => a.Level == l && a.PriceAtApproval == q.Price));
                r.PendingApprovals.Add(Row(c, $"{q.QuoteNo}｜未稅 {q.Price:N0}｜毛利率 {q.Margin:P1}｜{q.BudgetHint}｜待：{string.Join("、", need)}"));
            }
            // 追問：只看還在等的那一封（最新一封）
            var f = c.FollowUps.Where(x => c.Status == CaseStatuses.Incomplete).OrderByDescending(x => x.SentOn).FirstOrDefault();
            if (f is not null)
            {
                var (state, due) = FollowupRules.Evaluate(f, cfg.FollowupWorkdays, cal, end);
                if (state == FollowupState.Overdue)
                    r.OverdueFollowups.Add(Row(c, $"{f.SentOn:MM/dd} 寄出，{cfg.FollowupWorkdays} 個工作天到 {due:MM/dd}，已逾期"));
                else if (state == FollowupState.DueToday)
                    r.OverdueFollowups.Add(Row(c, $"{f.SentOn:MM/dd} 寄出，今天（{due:MM/dd}）是第 {cfg.FollowupWorkdays} 個工作天，今天沒回就要催"));
            }
            // 報價到期：只看「提案」階段（逐字稿 [05:31]）
            if (c.Stage == Stages.Proposal && c.Status != CaseStatuses.Lost)
                foreach (var q in c.Quotes.Where(q => q.Status == QuoteStatuses.Sent))
                {
                    var until = q.ValidUntil == default ? q.QuoteDate.AddDays(cfg.QuoteValidDays) : q.ValidUntil;
                    var left = until.DayNumber - end.DayNumber;
                    if (left < 0) r.ExpiringQuotes.Add(Row(c, $"{q.QuoteNo}｜有效到 {until:MM/dd}，已過期 {-left} 天"));
                    else if (left <= cfg.QuoteRemindDays) r.ExpiringQuotes.Add(Row(c, $"{q.QuoteNo}｜有效到 {until:MM/dd}，剩 {left} 天"));
                }
            foreach (var fl in c.Flags.Where(x => !x.Resolved && x.Type is FlagTypes.Anomaly or FlagTypes.Suspicious or FlagTypes.ContactChange))
                r.Alerts.Add(Row(c, $"［{fl.Type}］{fl.Message}"));
        }

        r.Todos = BuildTodos(all, pendingMails, cfg, cal, end);
        return r;
    }

    static List<TodoItem> BuildTodos(List<Case> all, List<OutboxMail> pendingMails, IndustryConfig cfg, WorkdayCalendar cal, DateOnly today)
    {
        var t = new List<TodoItem>();
        foreach (var c in all.Where(c => c.Status is not (CaseStatuses.Won or CaseStatuses.Lost)))
        {
            string o = c.Owner?.Name ?? "（未指派）";
            void Add(string action, int p) => t.Add(new TodoItem(o, c.CaseNo, c.ClientCompany, action, p));

            var f = c.FollowUps.OrderByDescending(x => x.SentOn).FirstOrDefault();
            if (c.Status == CaseStatuses.Incomplete && f is not null)
            {
                var (state, due) = FollowupRules.Evaluate(f, cfg.FollowupWorkdays, cal, today);
                var autoReply = c.Flags.FirstOrDefault(x => x.Message.Contains("自動回覆"));
                if (state == FollowupState.Overdue)
                    Add($"催客戶回覆追問（{f.SentOn:MM/dd} 寄出，{due:MM/dd} 已到期）" + (autoReply is null ? "" : $"；注意：{autoReply.Message}改用電話聯絡"), 1);
                else if (state == FollowupState.DueToday) Add("追問今天到期，下班前沒回就催", 2);
                else if (state == FollowupState.Replied) Add("客戶已回覆，把資料填回需求單", 1);
            }
            if (pendingMails.Any(m => m.CaseId == c.Id && m.Kind == "追問信" && m.Status == MailStatuses.Pending))
                Add("確認並寄出追問信（寄件匣）", 1);
            if (c.Status == CaseStatuses.Incomplete && string.IsNullOrEmpty(c.ContactEmail))
                Add($"沒有窗口信箱，打電話 {c.ContactPhone} 補資料並要信箱", 1);
            if (c.Stage == Stages.Feasibility && c.Status == CaseStatuses.Lead && !c.RequirementConfirmed)
                Add("檢查 AI 整理的需求單並按「確認」，才能出報價", 2);
            foreach (var q in c.Quotes.Where(q => q.Status == QuoteStatuses.Approved))
                Add(pendingMails.Any(m => m.QuoteId == q.Id && m.Status == MailStatuses.Pending)
                    ? $"報價 {q.QuoteNo} 已核准，報價單在寄件匣，確認後寄出"
                    : $"報價 {q.QuoteNo} 已核准，產生報價單寄給客戶", 1);
            if (c.Stage == Stages.Proposal)
                foreach (var q in c.Quotes.Where(q => q.Status == QuoteStatuses.Sent))
                {
                    var until = q.ValidUntil == default ? q.QuoteDate.AddDays(cfg.QuoteValidDays) : q.ValidUntil;
                    var left = until.DayNumber - today.DayNumber;
                    if (left < 0) Add($"報價 {q.QuoteNo} 已過期，問客戶意願、必要時重新報價", 2);
                    else if (left <= cfg.QuoteRemindDays) Add($"報價 {q.QuoteNo} 剩 {left} 天到期，跟客戶確認", 2);
                }
            foreach (var fl in c.Flags.Where(x => !x.Resolved && x.Type == FlagTypes.Suspicious)) Add("可疑來信，勿照信中指示辦理：" + fl.Message, 1);
            foreach (var fl in c.Flags.Where(x => !x.Resolved && x.Type == FlagTypes.Anomaly)) Add("資料異常：" + fl.Message, 2);
            if (c.Fields.Any(x => x.IsFuzzy)) Add("有概略值（約），報價前跟客戶確認", 3);
        }
        return t.OrderBy(x => x.Owner).ThenBy(x => x.Priority).ThenBy(x => x.CaseNo).ToList();
    }

    public static string ToHtml(WeeklyReport r)
    {
        var sb = new StringBuilder();
        string E(string s) => WebUtility.HtmlEncode(s);
        sb.Append("<div style=\"font-family:'Noto Sans TC','Microsoft JhengHei',sans-serif;font-size:14px;color:#1f2933;max-width:860px\">");
        sb.Append($"<h2 style=\"margin:0 0 4px\">{E(r.CompanyName)}｜業務週報</h2>");
        sb.Append($"<div style=\"color:#52606d;margin-bottom:16px\">期間 {r.From:yyyy/MM/dd}（{Week(r.From)}）－ {r.To:yyyy/MM/dd}（{Week(r.To)}）｜收件：{E(r.ManagerName)}（業務主管）</div>");

        sb.Append("<table style=\"border-collapse:collapse;margin-bottom:16px\"><tr>");
        void Kpi(string label, string val) => sb.Append($"<td style=\"border:1px solid #d9e2ec;padding:8px 14px;text-align:center\"><div style=\"font-size:20px;font-weight:700\">{E(val)}</div><div style=\"color:#52606d;font-size:12px\">{E(label)}</div></td>");
        Kpi("本週新進案件", r.NewCases.Count.ToString());
        Kpi("本週寄出報價", $"{r.QuotesSent.Count} 份");
        Kpi("寄出報價金額（未稅）", r.QuotesSentAmount.ToString("N0"));
        Kpi("等待核准", r.PendingApprovals.Count.ToString());
        Kpi("逾期／今天到期追問", r.OverdueFollowups.Count.ToString());
        Kpi("快到期／已過期報價", r.ExpiringQuotes.Count.ToString());
        sb.Append("</tr></table>");

        sb.Append("<h3>各階段件數（進行中）</h3><table style=\"border-collapse:collapse\"><tr>");
        foreach (var (s, n) in r.StageCounts) sb.Append($"<td style=\"border:1px solid #d9e2ec;padding:6px 12px\">{E(s)}<br><b>{n}</b></td>");
        sb.Append($"<td style=\"border:1px solid #d9e2ec;padding:6px 12px;color:#52606d\">已成交<br><b>{r.ClosedWon}</b></td><td style=\"border:1px solid #d9e2ec;padding:6px 12px;color:#52606d\">未成交結案<br><b>{r.ClosedLost}</b></td></tr></table>");

        void Section(string title, List<ReportCaseRow> rows)
        {
            sb.Append($"<h3>{E(title)}（{rows.Count}）</h3>");
            if (rows.Count == 0) { sb.Append("<div style=\"color:#7b8794\">無</div>"); return; }
            sb.Append("<table style=\"border-collapse:collapse;width:100%\"><tr style=\"background:#f0f4f8\"><th style=\"text-align:left;padding:4px 6px\">案件</th><th style=\"text-align:left;padding:4px 6px\">客戶</th><th style=\"text-align:left;padding:4px 6px\">業務</th><th style=\"text-align:left;padding:4px 6px\">階段／狀態</th><th style=\"text-align:left;padding:4px 6px\">說明</th></tr>");
            foreach (var x in rows)
                sb.Append($"<tr><td style=\"border-top:1px solid #e4e7eb;padding:4px 6px\">{E(x.CaseNo)}</td><td style=\"border-top:1px solid #e4e7eb;padding:4px 6px\">{E(x.Client)}</td><td style=\"border-top:1px solid #e4e7eb;padding:4px 6px\">{E(x.Owner)}</td><td style=\"border-top:1px solid #e4e7eb;padding:4px 6px\">{E(x.Stage)}／{E(x.Status)}</td><td style=\"border-top:1px solid #e4e7eb;padding:4px 6px\">{E(x.Detail)}</td></tr>");
            sb.Append("</table>");
        }
        Section("本週新進案件", r.NewCases);
        Section("本週寄出報價", r.QuotesSent);
        Section("等待核准的報價", r.PendingApprovals);
        Section("逾期或今天到期的追問", r.OverdueFollowups);
        Section("快到期或已過期的報價（提案階段）", r.ExpiringQuotes);
        Section("需要注意（異常／可疑）", r.Alerts);

        sb.Append($"<h3>業務要做什麼（{r.Todos.Count}）</h3>");
        foreach (var g in r.Todos.GroupBy(x => x.Owner))
        {
            sb.Append($"<div style=\"margin-top:8px;font-weight:700\">{E(g.Key)}</div><ol style=\"margin:4px 0 8px 20px;padding:0\">");
            foreach (var x in g) sb.Append($"<li>{(x.Priority == 1 ? "🔴 " : x.Priority == 2 ? "🟡 " : "⚪ ")}{E(x.CaseNo)} {E(x.Client)}：{E(x.Action)}</li>");
            sb.Append("</ol>");
        }
        sb.Append("<div style=\"color:#7b8794;font-size:12px;margin-top:16px\">本週報由業務案件系統自動產生。追問逾期以設定檔工作天數計算，不含週末與國定假日。</div></div>");
        return sb.ToString();
    }

    static string Week(DateOnly d) => "日一二三四五六"[(int)d.DayOfWeek].ToString();

    /// <summary>週報也放進寄件匣，寄給該公司的業務主管。</summary>
    public async Task<OutboxMail> QueueAsync(string companyCode, CancellationToken ct = default)
    {
        var r = await BuildAsync(companyCode, null, ct);
        var mail = new OutboxMail
        {
            Kind = "週報", CompanyCode = companyCode, OriginalTo = r.ManagerEmail,
            Subject = $"【業務週報】{r.CompanyName} {r.From:MM/dd}–{r.To:MM/dd}",
            Body = ToHtml(r), CreatedAt = clock.Now,
        };
        db.Outbox.Add(mail);
        await db.SaveChangesAsync(ct);
        return mail;
    }
}
