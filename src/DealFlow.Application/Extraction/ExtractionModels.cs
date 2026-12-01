namespace DealFlow.Application.Extraction;

/// <summary>一份原始素材（信／錄音逐字稿／筆記），還沒整理。</summary>
public class RawMaterial
{
    public string CompanyName { get; set; } = "";    // 試用客戶（資料夾名稱）
    public string FileName { get; set; } = "";
    public string Kind { get; set; } = "";           // 信 / 錄音 / 筆記
    public DateTime Date { get; set; }               // 客戶講話／寄信的時間（相對日期以這天為準）
    public string Text { get; set; } = "";
    // 信件專用
    public string FromName { get; set; } = "";
    public string FromEmail { get; set; } = "";
    public string ToEmail { get; set; } = "";
    public string Subject { get; set; } = "";
    public bool IsNewsletter { get; set; }
    public bool IsAutoReply { get; set; }
    public bool IsInternalForward { get; set; }
    public string ForwardedBody { get; set; } = "";  // 轉寄內容（用來判斷重複轉寄）
    // 錄音／筆記：記錄的業務
    public string RecordedBy { get; set; } = "";
}

public class ExtractedValue
{
    public string Value { get; set; } = "";
    public string Quote { get; set; } = "";          // 原文
    public bool Fuzzy { get; set; }                  // 約／上下／左右／以前…要再確認
    public bool SalesGuess { get; set; }             // 業務自己的猜測，不是客戶講的
    public string Note { get; set; } = "";           // 換算或推測說明
}

/// <summary>AI（或人工）從一份素材整理出的需求單草稿。只有資料，沒有金額計算。</summary>
public class ExtractionResult
{
    public string ClientCompany { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
    public string ContactName { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public string? AssignedSales { get; set; }       // 素材裡明講「之後由誰跟」
    public Dictionary<string, ExtractedValue> Fields { get; set; } = new();
    public List<string> Suspicious { get; set; } = new();   // 信裡要求系統做事的句子
    public List<string> ScopeInclude { get; set; } = new(); // 這案特別講要包含的
    public List<string> ScopeExclude { get; set; } = new(); // 這案特別講不包含的
    public List<string> Notes { get; set; } = new();        // 給業務的注意事項
    public string? ContactChangeRequest { get; set; }       // 客戶說窗口換人／改寄別的信箱
}
