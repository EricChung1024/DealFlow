using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DealFlow.Application.Config;
using DealFlow.Application.Extraction;
using DealFlow.Domain;

namespace DealFlow.Application.Cases;

public record IgnoredMaterial(RawMaterial Material, string Reason, string? RelatedEmail);

public class FieldCandidate
{
    public string Value { get; init; } = "";
    public string Kind { get; init; } = "";
    public DateTime Date { get; init; }
    public string File { get; init; } = "";
    public string Quote { get; init; } = "";
    public bool Fuzzy { get; init; }
    public bool SalesGuess { get; init; }
    public string Note { get; init; } = "";
}

/// <summary>整理後的一個案子（還沒寫進資料庫）。</summary>
public class CaseDraft
{
    public string ClientCompany { get; set; } = "";
    public HashSet<string> Aliases { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string ContactName { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public string? OwnerName { get; set; }
    public List<(RawMaterial M, ExtractionResult X)> Sources { get; } = new();
    public Dictionary<string, List<FieldCandidate>> Candidates { get; } = new();
    public Dictionary<string, FieldCandidate> Chosen { get; } = new();
    public List<CaseConflict> Conflicts { get; } = new();
    public List<CaseFlag> Flags { get; } = new();
    public List<string> ScopeInclude { get; } = new();
    public List<string> ScopeExclude { get; } = new();
    public List<string> Missing { get; } = new();
    public List<string> MissingLeadElements { get; } = new();
    public DateOnly FirstContact => DateOnly.FromDateTime(Sources.Min(s => s.M.Date));
    public bool IsLead => MissingLeadElements.Count == 0 && Missing.Count == 0;
}

/// <summary>
/// 把素材配成案子、合併欄位、找衝突、找缺漏（逐字稿 [01:17]–[03:28]）。
/// 只用規則，不用 AI；AI 只負責把單一素材抽成欄位草稿。
/// </summary>
public static class CaseBuilder
{
    /// <summary>電子報、自動回覆、重複轉寄不建案（[01:59]）。</summary>
    public static (List<RawMaterial> Kept, List<IgnoredMaterial> Ignored) Filter(IEnumerable<RawMaterial> materials)
    {
        var kept = new List<RawMaterial>();
        var ignored = new List<IgnoredMaterial>();
        var seenForward = new HashSet<string>();
        foreach (var m in materials.OrderBy(m => m.Date).ThenBy(m => m.FileName))
        {
            if (m.IsNewsletter) { ignored.Add(new(m, "電子報，不建案", null)); continue; }
            if (m.IsAutoReply) { ignored.Add(new(m, "自動回覆，不建案也不算客戶回覆", m.FromEmail)); continue; }
            if (m.IsInternalForward)
            {
                var key = Hash(Normalize(m.ForwardedBody));
                if (!seenForward.Add(key)) { ignored.Add(new(m, "同一封信被轉寄第二次，只算一次", null)); continue; }
            }
            kept.Add(m);
        }
        return (kept, ignored);
    }

    public static List<CaseDraft> Group(IEnumerable<(RawMaterial M, ExtractionResult X)> items)
    {
        var drafts = new List<CaseDraft>();
        foreach (var (m, x) in items.OrderBy(i => i.M.Date))
        {
            var draft = drafts.FirstOrDefault(d => Matches(d, x));
            if (draft is null)
            {
                draft = new CaseDraft { ClientCompany = x.ClientCompany };
                drafts.Add(draft);
            }
            draft.Aliases.Add(x.ClientCompany);
            foreach (var a in x.Aliases) draft.Aliases.Add(a);
            if (string.IsNullOrEmpty(draft.ContactEmail) && !string.IsNullOrEmpty(x.ContactEmail)) draft.ContactEmail = x.ContactEmail.ToLowerInvariant();
            draft.Sources.Add((m, x));
        }
        return drafts;
    }

    /// <summary>同一案：窗口信箱一樣，或公司名稱（全名／簡稱／英文）對得上（[01:54]）。</summary>
    public static bool Matches(CaseDraft d, ExtractionResult x)
    {
        if (!string.IsNullOrEmpty(d.ContactEmail) && !string.IsNullOrEmpty(x.ContactEmail))
            return string.Equals(d.ContactEmail, x.ContactEmail, StringComparison.OrdinalIgnoreCase);
        var names = new[] { x.ClientCompany }.Concat(x.Aliases).Select(CoreName).Where(s => s.Length >= 2).ToList();
        return d.Aliases.Select(CoreName).Any(a => a.Length >= 2 && names.Any(n => n.Contains(a) || a.Contains(n)));
    }

    public static bool MatchesCompany(string caseCompany, string contactEmail, CaseDraft d)
    {
        if (!string.IsNullOrEmpty(contactEmail) && string.Equals(contactEmail, d.ContactEmail, StringComparison.OrdinalIgnoreCase)) return true;
        var core = CoreName(caseCompany);
        return core.Length >= 2 && d.Aliases.Select(CoreName).Any(a => a.Length >= 2 && (a.Contains(core) || core.Contains(a)));
    }

    /// <summary>去掉公司型態字尾，方便比對簡稱。</summary>
    public static string CoreName(string s)
    {
        s = Regex.Replace(s ?? "", @"\s+", "");
        foreach (var suf in new[] { "股份有限公司", "有限公司", "社會福利基金會", "基金會", "聯合會計師事務所", "事務所", "診所" })
            if (s.EndsWith(suf) && s.Length > suf.Length + 1) s = s[..^suf.Length];
        return s.ToLowerInvariant();
    }

    /// <summary>
    /// 合併欄位：客戶來信 ＞ 錄音 ＞ 筆記，同類取新的（[01:17]）；
    /// 業務自己的猜測排最後。不同的值都列成衝突給業務看（[01:28]）。
    /// </summary>
    public static void Merge(CaseDraft d, IndustryConfig cfg, CompanyRules rules)
    {
        foreach (var (m, x) in d.Sources)
            foreach (var (code, v) in x.Fields)
            {
                if (string.IsNullOrWhiteSpace(v.Value)) continue;
                if (!d.Candidates.TryGetValue(code, out var list)) d.Candidates[code] = list = new();
                list.Add(new FieldCandidate
                {
                    Value = v.Value.Trim(), Kind = m.Kind, Date = m.Date, File = m.FileName, Quote = v.Quote,
                    Fuzzy = v.Fuzzy,
                    SalesGuess = v.SalesGuess, Note = v.Note,
                });
            }

        foreach (var (code, list) in d.Candidates)
        {
            var ordered = list
                .OrderBy(c => c.SalesGuess ? 1 : 0)
                .ThenBy(c => rules.SourcePriority.GetValueOrDefault(c.Kind, 99))
                .ThenByDescending(c => c.Date)
                .ToList();
            var chosen = ordered[0];
            d.Chosen[code] = chosen;
            foreach (var other in ordered.Skip(1).Where(o => !SameValue(o.Value, chosen.Value)).GroupBy(o => o.Value).Select(g => g.First()))
            {
                d.Conflicts.Add(new CaseConflict
                {
                    FieldCode = code,
                    ChosenValue = chosen.Value, ChosenSource = Label(chosen),
                    OtherValue = other.Value, OtherSource = Label(other),
                    Reason = ConflictReason(chosen, other, rules),
                });
            }
        }

        // 窗口資料
        d.ContactName = d.Chosen.GetValueOrDefault("contact_name")?.Value ?? d.Sources.Select(s => s.X.ContactName).FirstOrDefault(s => s.Length > 0) ?? "";
        d.ContactEmail = (d.Chosen.GetValueOrDefault("contact_email")?.Value ?? d.ContactEmail).ToLowerInvariant();
        d.ContactPhone = d.Chosen.GetValueOrDefault("contact_phone")?.Value ?? d.Sources.Select(s => s.X.ContactPhone).FirstOrDefault(s => s.Length > 0) ?? "";
        if (d.Chosen.TryGetValue("client_company", out var cc)) d.ClientCompany = cc.Value;

        foreach (var (m, x) in d.Sources)
        {
            foreach (var s in x.Suspicious) d.Flags.Add(new CaseFlag { Type = FlagTypes.Suspicious, Message = s, SourceFile = m.FileName });
            if (!string.IsNullOrEmpty(x.ContactChangeRequest))
                d.Flags.Add(new CaseFlag { Type = FlagTypes.ContactChange, Message = x.ContactChangeRequest + "（系統不會自動改收件人，請業務人工確認）", SourceFile = m.FileName });
            foreach (var n in x.Notes) d.Flags.Add(new CaseFlag { Type = FlagTypes.Note, Message = n, SourceFile = m.FileName });
            foreach (var s in x.ScopeInclude) if (!d.ScopeInclude.Contains(s)) d.ScopeInclude.Add(s);
            foreach (var s in x.ScopeExclude) if (!d.ScopeExclude.Contains(s)) d.ScopeExclude.Add(s);
        }
        foreach (var (code, c) in d.Chosen.Where(kv => kv.Value.Fuzzy))
            d.Flags.Add(new CaseFlag { Type = FlagTypes.Note, Message = $"「{cfg.Field(code)?.Name ?? code}」是概略值（{c.Quote}），標「約」，之後要跟客戶確認", SourceFile = c.File });

        ComputeMissing(d, cfg);
    }

    /// <summary>三要素＋設定檔必填（[03:13]）。</summary>
    public static void ComputeMissing(CaseDraft d, IndustryConfig cfg)
    {
        d.Missing.Clear(); d.MissingLeadElements.Clear();
        foreach (var f in cfg.Fields)
        {
            bool has = d.Chosen.ContainsKey(f.Code) && !string.IsNullOrWhiteSpace(d.Chosen[f.Code].Value);
            if (has) continue;
            if (!string.IsNullOrEmpty(f.LeadElement) && !d.MissingLeadElements.Contains(f.LeadElement)) d.MissingLeadElements.Add(f.LeadElement);
            if (f.Required) d.Missing.Add(f.Code);
        }
    }

    static bool SameValue(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase)
        || (decimal.TryParse(a, out var x) && decimal.TryParse(b, out var y) && x == y);

    static string Label(FieldCandidate c) => $"{c.Kind}｜{c.File}｜{c.Date:MM/dd}";

    static string ConflictReason(FieldCandidate chosen, FieldCandidate other, CompanyRules rules)
    {
        if (other.SalesGuess) return "被比下去的是業務自己的猜測，不是客戶說的";
        int pc = rules.SourcePriority.GetValueOrDefault(chosen.Kind, 99), po = rules.SourcePriority.GetValueOrDefault(other.Kind, 99);
        if (pc < po) return $"{chosen.Kind}比{other.Kind}可信，採用{chosen.Kind}";
        return $"同樣是{chosen.Kind}，採用日期較新的（{chosen.Date:MM/dd}）";
    }

    static string Normalize(string s) => Regex.Replace(s, @"\s+", "");
    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
