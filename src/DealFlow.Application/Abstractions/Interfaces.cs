using DealFlow.Application.Config;
using DealFlow.Application.Extraction;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Application.Abstractions;

public interface IConfigProvider
{
    string DataRoot { get; }
    IndustryConfig LoadIndustry(string fileName);
    IReadOnlyList<string> IndustryFiles();
    CompanyRules LoadRules();
    TrialClientSetup LoadClients();
    /// <summary>舊的案件追蹤表（每列一個欄名→值的字典）。</summary>
    List<Dictionary<string, string>> LoadTrackingRows();
}

public interface IAppDbContext
{
    DbSet<TrialCompany> TrialCompanies { get; }
    DbSet<Staff> Staff { get; }
    DbSet<AppUser> Users { get; }
    DbSet<Case> Cases { get; }
    DbSet<CaseField> CaseFields { get; }
    DbSet<CaseConflict> CaseConflicts { get; }
    DbSet<CaseFlag> CaseFlags { get; }
    DbSet<StageHistory> StageHistories { get; }
    DbSet<Source> Sources { get; }
    DbSet<FollowUp> FollowUps { get; }
    DbSet<Quote> Quotes { get; }
    DbSet<Approval> Approvals { get; }
    DbSet<OutboxMail> Outbox { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>「今天」。題目設定 2026-10-14，可在設定檔改。</summary>
public interface IClock
{
    DateOnly Today { get; }
    DateTime Now { get; }
}

public interface IMailSender
{
    bool IsConfigured { get; }
    string? TestInbox { get; }
    /// <summary>寄出；收件人一律改成測試信箱（教學設定）。回傳實際收件人。</summary>
    Task<string> SendAsync(OutboxMail mail, CancellationToken ct = default);
}

public interface IQuoteDocumentWriter
{
    /// <summary>依報價單範本產生 docx，回傳檔案路徑。</summary>
    string Write(QuoteDocumentModel model);
}

public interface IMaterialReader
{
    /// <summary>讀某家試用客戶的所有素材（信、錄音、筆記）。</summary>
    IReadOnlyList<RawMaterial> ReadAll(string companyName);
}

public interface IExtractor
{
    string Name { get; }
    /// <summary>把一份素材整理成需求單欄位草稿（只抽資料，不算錢）。</summary>
    Task<ExtractionResult?> ExtractAsync(RawMaterial material, IndustryConfig config, CancellationToken ct = default);
}
