using System.Text;
using DealFlow.Application.Config;
using DealFlow.Domain;

namespace DealFlow.Application.Mail;

/// <summary>追問信：缺的東西一封信一次問完、逐條列（逐字稿 [03:06]），只寄登記窗口、副本給負責業務（[03:28]）。</summary>
public static class FollowUpComposer
{
    public static OutboxMail Compose(Case c, IndustryConfig cfg, TrialCompany company, Staff? owner,
        IReadOnlyList<string> missingCodes, IReadOnlyList<CaseField> fuzzyFields)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{c.ContactName} 您好：");
        sb.AppendLine();
        sb.AppendLine($"感謝貴單位與{company.Name}聯繫。為了盡快提供正式報價，還需要請您協助提供以下資料：");
        sb.AppendLine();
        int i = 1;
        foreach (var code in missingCodes)
        {
            var f = cfg.Field(code);
            if (f is null) continue;
            sb.AppendLine($"{i++}. {f.Name}{Hint(f)}");
        }
        if (fuzzyFields.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("另外，以下內容目前是概略數字，也請幫忙確認：");
            foreach (var ff in fuzzyFields)
            {
                var f = cfg.Field(ff.Code);
                if (f is null) continue;
                sb.AppendLine(f.Type == "日期"
                    ? $"{i++}. {f.Name}：目前暫記約 {ff.Value.Replace('-', '/')}，請提供確切日期"
                    : $"{i++}. {f.Name}：目前記錄為「約 {Display(f, ff.Value)}」，是否正確？");
            }
        }
        sb.AppendLine();
        sb.AppendLine("以上資料可直接回覆本信，我們收到後會盡快整理報價給您。");
        sb.AppendLine();
        sb.AppendLine(company.Name);
        if (owner is not null) sb.AppendLine($"{owner.Name}　{owner.Email}");

        return new OutboxMail
        {
            Kind = "追問信",
            CompanyCode = c.CompanyCode,
            CaseId = c.Id,
            OriginalTo = c.ContactEmail,
            OriginalCc = owner?.Email ?? "",
            Subject = $"【{company.Name}】{c.ClientCompany} 需求資料補充（{c.CaseNo}）",
            Body = sb.ToString(),
        };
    }

    static string Hint(FieldDef f)
    {
        var parts = new List<string>();
        if (f.Type == "是否") return "（請回覆：需要／不需要）";
        if (f.Options.Count > 0) parts.Add("可選：" + string.Join("／", f.Options));
        if (f.Type == "日期") parts.Add("請提供確切日期");
        if (!string.IsNullOrEmpty(f.Unit)) parts.Add("單位：" + f.Unit);
        if (f.Code == "budget") parts.Add("未稅金額，可提供區間");
        return parts.Count > 0 ? "（" + string.Join("；", parts) + "）" : "";
    }

    public static string Display(FieldDef f, string v) => f.Type switch
    {
        "是否" => v == "1" ? "是" : "否",
        "數字" when decimal.TryParse(v, out var d) => d.ToString("#,0.##") + f.Unit,
        _ => v,
    };
}

/// <summary>寄出前的安全檢查：不能出現內部數字字眼、不能出現別家客戶的名字（逐字稿 [04:59][08:03]）。</summary>
public static class LeakGuard
{
    public static readonly string[] InternalWords = { "成本", "管理費", "毛利", "底價" };

    public static List<string> Check(string text, IEnumerable<string> otherClientNames, bool checkInternalWords)
    {
        var problems = new List<string>();
        if (checkInternalWords)
            foreach (var w in InternalWords)
                if (text.Contains(w)) problems.Add($"出現內部用語「{w}」");
        foreach (var n in otherClientNames.Where(n => n.Length >= 2).Distinct())
            if (text.Contains(n)) problems.Add($"出現別家客戶名稱「{n}」");
        return problems;
    }
}
