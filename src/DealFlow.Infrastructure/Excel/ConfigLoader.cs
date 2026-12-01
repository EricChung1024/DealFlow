using System.Globalization;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Config;
using DealFlow.Domain;

namespace DealFlow.Infrastructure.Excel;

/// <summary>讀產業設定檔、公司規則、試用客戶設定。換一個產業只要放一個新的設定檔。</summary>
public class ConfigLoader(string dataRoot) : IConfigProvider
{
    public string DataRoot => dataRoot;
    string ConfigDir => Path.Combine(dataRoot, "config");

    public IndustryConfig LoadIndustry(string fileName)
    {
        var path = Path.Combine(ConfigDir, fileName);
        if (!File.Exists(path)) throw new FileNotFoundException($"找不到產業設定檔：{fileName}");
        var all = XlsxReader.ReadAll(path);
        var cfg = new IndustryConfig { FileName = fileName, Name = Path.GetFileNameWithoutExtension(fileName).Replace("產業設定_", "") };
        List<List<string>> Sheet(string n) => all.TryGetValue(n, out var r) ? r : throw new InvalidDataException($"{fileName} 缺少分頁「{n}」");

        foreach (var r in XlsxReader.Table(Sheet("需求欄位"), "欄位代碼"))
        {
            if (string.IsNullOrEmpty(r.GetValueOrDefault("欄位代碼"))) continue;
            cfg.Fields.Add(new FieldDef
            {
                Code = r["欄位代碼"],
                Name = r.GetValueOrDefault("欄位名稱", ""),
                Dimension = r.GetValueOrDefault("共通維度", ""),
                Type = r.GetValueOrDefault("型別", "文字"),
                Unit = r.GetValueOrDefault("單位", ""),
                Options = r.GetValueOrDefault("選項", "").Split('／', '/').Select(s => s.Trim()).Where(s => s.Length > 0).ToList(),
                Required = r.GetValueOrDefault("必填", "") == "是",
                LeadElement = r.GetValueOrDefault("線索三要素", ""),
                Note = r.GetValueOrDefault("說明", ""),
            });
        }
        foreach (var r in XlsxReader.Table(Sheet("試算參數"), "參數代碼"))
        {
            if (string.IsNullOrEmpty(r.GetValueOrDefault("參數代碼"))) continue;
            cfg.Parameters[r["參數代碼"]] = Num(r.GetValueOrDefault("數值", "0"));
            cfg.ParameterNames[r["參數代碼"]] = r.GetValueOrDefault("參數名稱", "");
        }
        foreach (var r in XlsxReader.Table(Sheet("衍生計算"), "代碼"))
            if (!string.IsNullOrEmpty(r.GetValueOrDefault("代碼")))
                cfg.Derived.Add(new FormulaRow(r["代碼"], r.GetValueOrDefault("名稱", ""), "", r.GetValueOrDefault("公式", "")));
        foreach (var r in XlsxReader.Table(Sheet("計價項目"), "項目代碼"))
        {
            if (string.IsNullOrEmpty(r.GetValueOrDefault("項目代碼"))) continue;
            var formula = r.FirstOrDefault(kv => kv.Key.StartsWith("金額公式")).Value ?? "0";
            cfg.Items.Add(new FormulaRow(r["項目代碼"], r.GetValueOrDefault("項目名稱", ""), r.GetValueOrDefault("類別", ""), formula));
        }
        foreach (var r in XlsxReader.Table(Sheet("範圍項目"), "條件"))
            if (!string.IsNullOrEmpty(r.GetValueOrDefault("項目")))
                cfg.Scope.Add(new ScopeRow(r["項目"], r.GetValueOrDefault("條件", "1"), r.GetValueOrDefault("條件成立時", ""), r.GetValueOrDefault("條件不成立時", "")));
        foreach (var r in XlsxReader.Table(Sheet("提醒設定"), "代碼"))
            if (!string.IsNullOrEmpty(r.GetValueOrDefault("代碼")))
                cfg.Reminders[r["代碼"]] = Num(r.GetValueOrDefault("數值", "0"));
        return cfg;
    }

    public IReadOnlyList<string> IndustryFiles() =>
        Directory.GetFiles(ConfigDir, "產業設定_*.xlsx").Select(Path.GetFileName).OfType<string>().OrderBy(s => s).ToList();

    public CompanyRules LoadRules()
    {
        var rules = new CompanyRules();
        var path = Path.Combine(ConfigDir, "公司規則.xlsx");
        if (!File.Exists(path)) return rules;
        var all = XlsxReader.ReadAll(path);
        if (all.TryGetValue("核准規則", out var a))
            foreach (var r in XlsxReader.Table(a, "代碼"))
            {
                var v = Num(r.GetValueOrDefault("數值", "0"));
                switch (r["代碼"])
                {
                    case "gm_margin_below": rules.GmMarginBelow = v; break;
                    case "gm_total_at_least": rules.GmTotalAtLeast = v; break;
                    case "tax_rate": rules.TaxRate = v; break;
                }
            }
        if (all.TryGetValue("來源優先序", out var p))
        {
            rules.SourcePriority.Clear();
            foreach (var r in XlsxReader.Table(p, "來源類型"))
                rules.SourcePriority[r["來源類型"]] = (int)Num(r.Values.ElementAt(1));
        }
        if (all.TryGetValue("國定假日", out var h))
            foreach (var r in XlsxReader.Table(h, "日期"))
                if (XlsxReader.ParseDate(r["日期"]) is { } d) rules.Holidays.Add(d);
        if (all.TryGetValue("模糊用語", out var f))
            rules.FuzzyWords = XlsxReader.Table(f, "用語").Select(r => r["用語"]).Where(s => s.Length > 0).ToList();
        return rules;
    }

    public TrialClientSetup LoadClients()
    {
        var all = XlsxReader.ReadAll(Path.Combine(dataRoot, "clients", "試用客戶設定.xlsx"));
        var setup = new TrialClientSetup();
        foreach (var r in XlsxReader.Table(all["客戶"], "客戶代碼"))
            setup.Companies.Add(new TrialCompany
            {
                Code = r["客戶代碼"], Name = r.GetValueOrDefault("公司名稱", ""), Industry = r.GetValueOrDefault("產業", ""),
                ConfigFile = r.GetValueOrDefault("產業設定檔", ""), MailDomain = r.GetValueOrDefault("信箱網域", ""),
            });
        foreach (var r in XlsxReader.Table(all["人員"], "客戶代碼"))
            setup.Staff.Add(new Staff
            {
                CompanyCode = r["客戶代碼"], Name = r.GetValueOrDefault("姓名", ""),
                Title = r.GetValueOrDefault("職務", ""), Email = r.GetValueOrDefault("信箱", ""),
            });
        return setup;
    }

    public List<Dictionary<string, string>> LoadTrackingRows()
    {
        var file = Directory.GetFiles(Path.Combine(dataRoot, "clients"), "案件追蹤表*.xlsx").OrderBy(f => f).LastOrDefault();
        if (file is null) return new();
        var all = XlsxReader.ReadAll(file);
        return XlsxReader.Table(all.Values.First(), "案件編號");
    }

    static decimal Num(string s) =>
        decimal.TryParse(s.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0m;
}
