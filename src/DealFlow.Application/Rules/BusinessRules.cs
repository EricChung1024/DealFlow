using DealFlow.Application.Config;
using DealFlow.Domain;

namespace DealFlow.Application.Rules;

/// <summary>工作天計算：不含週末與國定假日（逐字稿 [03:56]），從寄出日的下一個工作天開始算（[04:09]）。</summary>
public class WorkdayCalendar(IEnumerable<DateOnly> holidays)
{
    readonly HashSet<DateOnly> _holidays = holidays.ToHashSet();

    public bool IsWorkday(DateOnly d) =>
        d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !_holidays.Contains(d);

    /// <summary>寄出日之後第 n 個工作天。</summary>
    public DateOnly AddWorkdays(DateOnly sent, int n)
    {
        var d = sent;
        int count = 0;
        while (count < n)
        {
            d = d.AddDays(1);
            if (IsWorkday(d)) count++;
        }
        return d;
    }
}

public enum FollowupState { Waiting, DueToday, Overdue, Replied }

public static class FollowupRules
{
    /// <summary>
    /// 第 N 個工作天當天 = 今天到期；過了第 N 個工作天還沒回 = 逾期要催。
    /// （推測：逐字稿只說「N 個工作天沒回就要催」，我們解讀為 N 個工作天都過完。）
    /// </summary>
    public static (FollowupState State, DateOnly Due) Evaluate(FollowUp f, int workdays, WorkdayCalendar cal, DateOnly today)
    {
        var due = cal.AddWorkdays(f.SentOn, workdays);
        if (f.RepliedOn is not null) return (FollowupState.Replied, due);
        if (today > due) return (FollowupState.Overdue, due);
        if (today == due) return (FollowupState.DueToday, due);
        return (FollowupState.Waiting, due);
    }
}

public static class ApprovalLevels
{
    public const string Manager = "業務主管";
    public const string GeneralManager = "總經理";
}

/// <summary>核准規則（逐字稿 [05:40][05:57][06:07][06:12]）。</summary>
public static class ApprovalPolicy
{
    public static List<string> RequiredLevels(decimal margin, long taxIncluded, CompanyRules rules)
    {
        var levels = new List<string> { ApprovalLevels.Manager }; // 所有報價都要業務主管
        if (margin < rules.GmMarginBelow || taxIncluded >= rules.GmTotalAtLeast)
            levels.Add(ApprovalLevels.GeneralManager);
        return levels;
    }

    public static List<string> Reasons(decimal margin, long taxIncluded, CompanyRules rules)
    {
        var r = new List<string> { "所有報價都要業務主管核准" };
        if (margin < rules.GmMarginBelow) r.Add($"毛利率 {margin:P1} 低於 {rules.GmMarginBelow:P0}，要加總經理");
        if (taxIncluded >= rules.GmTotalAtLeast) r.Add($"含稅總價 {taxIncluded:N0} 元達 {rules.GmTotalAtLeast:N0} 元，要加總經理");
        return r;
    }

    /// <summary>核准人一定要在人員名單裡、同一家公司、職務相符。客戶自稱主管不算。</summary>
    public static bool CanApprove(Staff? approver, string companyCode, string level) =>
        approver is not null && approver.CompanyCode == companyCode && approver.Title == level;

    /// <summary>報價的核准是否齊全（核准時的價格必須等於現在的價格，改價後舊核准作廢）。</summary>
    public static bool IsFullyApproved(Quote q)
    {
        var need = q.RequiredApprovals.Split(',', StringSplitOptions.RemoveEmptyEntries);
        return need.All(l => q.Approvals.Any(a => a.Level == l && a.PriceAtApproval == q.Price));
    }
}

public class StageException(string message) : Exception(message);

/// <summary>階段只能一步一步往下走，條件不符就擋（逐字稿 [06:33]–[06:57]）。</summary>
public static class StageMachine
{
    public static string? Next(string stage)
    {
        int i = Array.IndexOf(Stages.Flow, stage);
        return i >= 0 && i + 1 < Stages.Flow.Length ? Stages.Flow[i + 1] : null;
    }

    /// <summary>回傳不能前進的原因；空清單代表可以。</summary>
    public static List<string> BlockersToAdvance(Case c, IReadOnlyList<string> missingFields)
    {
        var b = new List<string>();
        if (c.Status is CaseStatuses.Lost or CaseStatuses.Won) { b.Add("案件已結案"); return b; }
        switch (c.Stage)
        {
            case Stages.Feasibility:
                if (missingFields.Count > 0) b.Add("還缺資料：" + string.Join("、", missingFields));
                if (!c.RequirementConfirmed) b.Add("需求單還沒經業務確認");
                break;
            case Stages.Proposal:
                var sent = c.Quotes.Any(q => q.Status == QuoteStatuses.Sent && ApprovalPolicy.IsFullyApproved(q));
                if (!sent) b.Add("報價要先核准並寄出");
                break;
            case Stages.ScopeConfirm:
                if (!c.ScopeConfirmedByClient) b.Add("業務要先標記「客戶已確認範圍」");
                break;
            case Stages.Negotiation:
                b.Add("由業務標記「成交」進入簽約");
                break;
            case Stages.Contract:
                b.Add("已在最後階段");
                break;
        }
        return b;
    }
}
