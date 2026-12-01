using System.Globalization;
using DealFlow.Application.Config;

namespace DealFlow.Application.Pricing;

public record PricedItem(string Code, string Name, string Category, long Amount, string Description);

public record ScopeResult(List<string> Included, List<string> Excluded);

public class PricingResult
{
    public Dictionary<string, decimal> Derived { get; set; } = new();
    public List<PricedItem> Items { get; set; } = new();
    public long Cost { get; set; }
    public long Management { get; set; }
    public long CostPlusMgmt => Cost + Management;
    public long SuggestedPrice { get; set; }
    public long FloorPrice { get; set; }
    public long Price { get; set; }
    public decimal Margin { get; set; }
    public long TaxIncluded { get; set; }
    public string BudgetHint { get; set; } = "";
    public long? BudgetGap { get; set; }
    public ScopeResult Scope { get; set; } = new(new(), new());
}

/// <summary>試算說明 v1.0 第 2、3、5 節。金額只由這裡算，AI 不碰（逐字稿 [04:20]）。</summary>
public static class PricingService
{
    public static Dictionary<string, object?> BuildEnv(IndustryConfig cfg, IReadOnlyDictionary<string, string> values)
    {
        var env = new Dictionary<string, object?>();
        foreach (var (k, v) in cfg.Parameters) env[k] = v;
        foreach (var f in cfg.Fields)
        {
            values.TryGetValue(f.Code, out var raw);
            env[f.Code] = ConvertValue(f, raw);
        }
        return env;
    }

    public static object? ConvertValue(FieldDef f, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            // 設定檔說明寫「未提及填 0／填 1」的欄位，照說明補預設值
            var m = System.Text.RegularExpressions.Regex.Match(f.Note, @"未提及填\s*(\d+)");
            if (m.Success) return decimal.Parse(m.Groups[1].Value);
            return null;
        }
        raw = raw.Trim();
        return f.Type switch
        {
            "數字" => decimal.Parse(raw.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture),
            "是否" => raw is "1" or "是" or "true" or "True" ? 1m : 0m,
            "日期" => DateOnly.Parse(raw, CultureInfo.InvariantCulture),
            _ => raw,
        };
    }

    public static PricingResult Calculate(IndustryConfig cfg, CompanyRules rules,
        IReadOnlyDictionary<string, string> values, long? manualPrice = null)
    {
        var env = BuildEnv(cfg, values);
        var result = new PricingResult();

        // 衍生計算：由上而下
        foreach (var d in cfg.Derived)
        {
            var v = FormulaEngine.EvaluateNumber(d.Formula, env);
            env[d.Code] = v;
            result.Derived[d.Code] = v;
        }

        // 計價項目：由上而下、每項四捨五入到元，後面的項目可以引用前面的
        foreach (var it in cfg.Items)
        {
            var amount = FormulaEngine.RoundHalfUp(FormulaEngine.EvaluateNumber(it.Formula, env));
            env[it.Code] = (decimal)amount;
            result.Items.Add(new PricedItem(it.Code, it.Name, it.Category, amount, Describe(cfg, it, env)));
        }

        var p = cfg.Parameters;
        result.Cost = result.Items.Sum(i => i.Amount);
        result.Management = FormulaEngine.RoundHalfUp(result.Cost * p["mgmt_rate"]);
        result.SuggestedPrice = FormulaEngine.RoundHalfUp(result.CostPlusMgmt / (1 - p["target_margin"]));
        result.FloorPrice = FormulaEngine.RoundHalfUp(result.CostPlusMgmt / (1 - p["min_margin"]));
        ApplyPrice(result, rules, manualPrice ?? result.SuggestedPrice);

        // 議價底價提示（試算說明第 5 節）
        if (env.GetValueOrDefault("budget") is decimal budget)
        {
            var b = (long)budget;
            if (b < result.FloorPrice) { result.BudgetHint = "預算低於底價"; result.BudgetGap = result.FloorPrice - b; }
            else if (b < result.SuggestedPrice) { result.BudgetHint = "可議價空間"; result.BudgetGap = b - result.FloorPrice; }
            else { result.BudgetHint = "預算充足"; result.BudgetGap = b - result.SuggestedPrice; }
        }

        result.Scope = Scope(cfg, env);
        return result;
    }

    /// <summary>業務改價後重算毛利與含稅（逐字稿 [05:07]）。</summary>
    public static void ApplyPrice(PricingResult r, CompanyRules rules, long price)
    {
        r.Price = price;
        r.Margin = price == 0 ? 0 : Math.Round((decimal)(price - r.Cost - r.Management) / price, 4);
        r.TaxIncluded = FormulaEngine.RoundHalfUp(price * (1 + rules.TaxRate));
    }

    public static ScopeResult Scope(IndustryConfig cfg, Dictionary<string, object?> env)
    {
        var inc = new List<string>(); var exc = new List<string>();
        foreach (var s in cfg.Scope)
        {
            bool ok;
            try { ok = FormulaEngine.EvaluateNumber(string.IsNullOrWhiteSpace(s.Condition) ? "1" : s.Condition, env) != 0; }
            catch (FormulaException) { ok = false; }
            var label = ok ? s.WhenTrue : s.WhenFalse;
            if (label == "包含") inc.Add(s.Item);
            else if (label == "不包含") exc.Add(s.Item);
        }
        return new ScopeResult(inc, exc);
    }

    /// <summary>報價單上的「數量與說明」：只列需求欄位與衍生值，絕不列單價參數（那是成本）。</summary>
    static string Describe(IndustryConfig cfg, FormulaRow item, Dictionary<string, object?> env)
    {
        var parts = new List<string>();
        foreach (var id in FormulaEngine.Identifiers(item.Formula))
        {
            if (cfg.Parameters.ContainsKey(id)) continue;
            if (cfg.Items.Any(i => i.Code == id)) continue;
            var field = cfg.Field(id);
            var derived = cfg.Derived.FirstOrDefault(d => d.Code == id);
            if (field is null && derived is null) continue;
            var v = env.GetValueOrDefault(id);
            if (field?.Type == "是否") continue; // 「需要舞台 是」不必寫進說明
            if (derived is not null && derived.Name.Contains("係數")) continue; // 加成係數屬內部計價邏輯
            string name = field?.Name ?? derived!.Name;
            string unit = field?.Unit ?? "";
            string shown = Fmt(v);
            // 衍生名稱裡的括號註解（例：規模（1 小／2 中／3 大））：把代號換成文字
            int paren = name.IndexOf('（');
            if (paren > 0)
            {
                var legend = name[(paren + 1)..].TrimEnd('）');
                foreach (var pair in legend.Split('／', '/'))
                {
                    var kv = pair.Trim().Split(' ', 2);
                    if (kv.Length == 2 && kv[0] == shown) shown = kv[1];
                }
                name = name[..paren];
            }
            parts.Add($"{name} {shown}{unit}");
        }
        return parts.Count == 0 ? "一式" : string.Join("；", parts);
    }

    static string Fmt(object? v) => v switch
    {
        decimal d when d == Math.Truncate(d) => d.ToString("#,0", CultureInfo.InvariantCulture),
        decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
        DateOnly dt => dt.ToString("yyyy-MM-dd"),
        null => "",
        _ => v.ToString() ?? ""
    };
}
