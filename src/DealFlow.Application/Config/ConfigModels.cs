namespace DealFlow.Application.Config;

/// <summary>產業設定檔讀進來的樣子。所有產業差異只放在這裡，程式不寫死（逐字稿 [00:16][02:43]）。</summary>
public class IndustryConfig
{
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public List<FieldDef> Fields { get; set; } = new();
    public Dictionary<string, decimal> Parameters { get; set; } = new();
    public Dictionary<string, string> ParameterNames { get; set; } = new();
    public List<FormulaRow> Derived { get; set; } = new();
    public List<FormulaRow> Items { get; set; } = new();
    public List<ScopeRow> Scope { get; set; } = new();
    public Dictionary<string, decimal> Reminders { get; set; } = new();

    public int FollowupWorkdays => (int)Reminders.GetValueOrDefault("followup_workdays", 3);
    public int QuoteValidDays => (int)Reminders.GetValueOrDefault("quote_valid_days", 14);
    public int QuoteRemindDays => (int)Reminders.GetValueOrDefault("quote_remind_days", 3);

    public FieldDef? Field(string code) => Fields.FirstOrDefault(f => f.Code == code);
}

public class FieldDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Dimension { get; set; } = "";
    public string Type { get; set; } = "文字";      // 文字 / 數字 / 日期 / 是否 / 選項
    public string Unit { get; set; } = "";
    public List<string> Options { get; set; } = new();
    public bool Required { get; set; }
    public string LeadElement { get; set; } = "";   // 窗口 / 啟動時間 / 預算（線索三要素）
    public string Note { get; set; } = "";
}

public record FormulaRow(string Code, string Name, string Category, string Formula);

public record ScopeRow(string Item, string Condition, string WhenTrue, string WhenFalse);

/// <summary>公司共通規則（公司規則.xlsx）：核准門檻、來源可信度、國定假日。</summary>
public class CompanyRules
{
    public decimal GmMarginBelow { get; set; } = 0.15m;
    public decimal GmTotalAtLeast { get; set; } = 2_000_000m;
    public decimal TaxRate { get; set; } = 0.05m;
    public Dictionary<string, int> SourcePriority { get; set; } = new() { ["信"] = 1, ["錄音"] = 2, ["筆記"] = 3 };
    public HashSet<DateOnly> Holidays { get; set; } = new();
    public List<string> FuzzyWords { get; set; } = new() { "約", "大概", "上下", "左右", "差不多", "應該" };
}

public class TrialClientSetup
{
    public List<Domain.TrialCompany> Companies { get; set; } = new();
    public List<Domain.Staff> Staff { get; set; } = new();
}
