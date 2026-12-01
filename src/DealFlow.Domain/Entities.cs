namespace DealFlow.Domain;

/// <summary>試用客戶（千早數位的客戶，例如聆悅客服管理）。資料來源：試用客戶設定.xlsx「客戶」分頁。</summary>
public class TrialCompany
{
    public string Code { get; set; } = "";          // LY / NX / MQ
    public string Name { get; set; } = "";
    public string Industry { get; set; } = "";
    public string ConfigFile { get; set; } = "";    // 產業設定檔檔名
    public string MailDomain { get; set; } = "";
}

/// <summary>試用客戶的人員。誰是主管、總經理只看這張表（逐字稿 [06:12][06:22]）。</summary>
public class Staff
{
    public int Id { get; set; }
    public string CompanyCode { get; set; } = "";
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";         // 總經理 / 業務主管 / 業務
    public string Email { get; set; } = "";
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Sales = "Sales";
    public const string Marketing = "Marketing";
    public const string Viewer = "Viewer";
}

public class AppUser
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = Roles.Viewer;
    public int? StaffId { get; set; }
    public Staff? Staff { get; set; }
}

public static class Stages
{
    public const string Feasibility = "可行性評估";
    public const string Proposal = "提案";
    public const string ScopeConfirm = "範圍確認";
    public const string Negotiation = "議價";
    public const string Contract = "簽約";
    public static readonly string[] Flow = { Feasibility, Proposal, ScopeConfirm, Negotiation, Contract };
}

public static class CaseStatuses
{
    public const string Incomplete = "待補資料";
    public const string Lead = "線索";
    public const string InProgress = "進行中";
    public const string Won = "已成交";
    public const string Lost = "未成交結案";
}

public class Case
{
    public int Id { get; set; }
    public string CaseNo { get; set; } = "";
    public string CompanyCode { get; set; } = "";
    public string ClientCompany { get; set; } = "";
    public string ContactName { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public int? OwnerStaffId { get; set; }
    public Staff? Owner { get; set; }
    public string Stage { get; set; } = Stages.Feasibility;
    public string Status { get; set; } = CaseStatuses.Incomplete;
    public DateOnly CreatedOn { get; set; }
    public DateOnly? FirstContactOn { get; set; }
    public DateOnly UpdatedOn { get; set; }
    public bool RequirementConfirmed { get; set; }
    public string? RequirementConfirmedBy { get; set; }
    public DateTime? RequirementConfirmedAt { get; set; }
    public bool ScopeConfirmedByClient { get; set; }
    public string? LostReason { get; set; }
    public bool IsLegacy { get; set; }               // 從舊追蹤表匯入
    public string Remarks { get; set; } = "";
    public List<CaseField> Fields { get; set; } = new();
    public List<CaseConflict> Conflicts { get; set; } = new();
    public List<CaseFlag> Flags { get; set; } = new();
    public List<StageHistory> History { get; set; } = new();
    public List<FollowUp> FollowUps { get; set; } = new();
    public List<Quote> Quotes { get; set; } = new();
    public List<Source> Sources { get; set; } = new();
}

/// <summary>需求單上的一個欄位值。欄位清單來自產業設定檔「需求欄位」分頁。</summary>
public class CaseField
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public string Code { get; set; } = "";
    public string Value { get; set; } = "";          // 一律存文字；日期 yyyy-MM-dd；是否 1/0
    public bool IsFuzzy { get; set; }                // 「約」：要再跟客戶確認
    public string SourceFile { get; set; } = "";
    public string Quote { get; set; } = "";          // 原文
    public bool EditedBySales { get; set; }
}

public class CaseConflict
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public string FieldCode { get; set; } = "";
    public string ChosenValue { get; set; } = "";
    public string ChosenSource { get; set; } = "";
    public string OtherValue { get; set; } = "";
    public string OtherSource { get; set; } = "";
    public string Reason { get; set; } = "";
}

public static class FlagTypes
{
    public const string Suspicious = "可疑內容";
    public const string Anomaly = "資料異常";
    public const string Note = "業務注意";
    public const string ContactChange = "窗口變更待確認";
}

public class CaseFlag
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public string Type { get; set; } = FlagTypes.Note;
    public string Message { get; set; } = "";
    public string SourceFile { get; set; } = "";
    public bool Resolved { get; set; }
}

public class StageHistory
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public string FromStage { get; set; } = "";
    public string ToStage { get; set; } = "";
    public string FromStatus { get; set; } = "";
    public string ToStatus { get; set; } = "";
    public string By { get; set; } = "";
    public DateTime At { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>素材：一封信、一份錄音逐字稿或一份筆記。</summary>
public class Source
{
    public int Id { get; set; }
    public string CompanyCode { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Kind { get; set; } = "";           // 信 / 錄音 / 筆記
    public DateTime Date { get; set; }
    public string SalesName { get; set; } = "";
    public string? IgnoredReason { get; set; }       // 電子報、自動回覆、重複轉寄
    public int? CaseId { get; set; }
    public string Summary { get; set; } = "";
}

public class FollowUp
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public DateOnly SentOn { get; set; }
    public DateOnly? RepliedOn { get; set; }
    public string Items { get; set; } = "";          // 問了哪些項目
    public int? OutboxMailId { get; set; }
    public bool IsLegacy { get; set; }
}

public static class QuoteStatuses
{
    public const string Draft = "草稿";
    public const string PendingApproval = "待核准";
    public const string Approved = "已核准";
    public const string Sent = "已寄出";
    public const string Superseded = "已作廢";
}

public class Quote
{
    public int Id { get; set; }
    public int CaseId { get; set; }
    public string QuoteNo { get; set; } = "";
    public DateOnly QuoteDate { get; set; }
    public DateOnly ValidUntil { get; set; }
    public long Cost { get; set; }
    public long Management { get; set; }
    public long SuggestedPrice { get; set; }
    public long FloorPrice { get; set; }
    public long Price { get; set; }                  // 實際報價（未稅），業務可改
    public bool IsManualPrice { get; set; }
    public decimal Margin { get; set; }
    public long TaxIncluded { get; set; }
    public string ItemsJson { get; set; } = "[]";
    public string ScopeJson { get; set; } = "{}";
    public string BudgetHint { get; set; } = "";
    public string RequiredApprovals { get; set; } = ""; // 逗號分隔：業務主管,總經理
    public string Status { get; set; } = QuoteStatuses.Draft;
    public DateOnly? SentOn { get; set; }
    public string? DocumentPath { get; set; }
    public bool IsLegacy { get; set; }
    public string LegacyApproval { get; set; } = "";
    public List<Approval> Approvals { get; set; } = new();
}

public class Approval
{
    public int Id { get; set; }
    public int QuoteId { get; set; }
    public string Level { get; set; } = "";          // 業務主管 / 總經理
    public int ApproverStaffId { get; set; }
    public string ApproverName { get; set; } = "";
    public DateTime At { get; set; }
    public long PriceAtApproval { get; set; }
}

public static class MailStatuses
{
    public const string Pending = "待寄出";
    public const string Sent = "已寄出";
    public const string Blocked = "已攔截";
    public const string Failed = "寄送失敗";
}

public class OutboxMail
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";           // 追問信 / 報價單 / 週報
    public string CompanyCode { get; set; } = "";
    public int? CaseId { get; set; }
    public int? QuoteId { get; set; }
    public string OriginalTo { get; set; } = "";
    public string OriginalCc { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string? AttachmentPath { get; set; }
    public string Status { get; set; } = MailStatuses.Pending;
    public string? ActualTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? Error { get; set; }
}
