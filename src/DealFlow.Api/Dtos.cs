using System.Text.Json;
using DealFlow.Application.Config;
using DealFlow.Application.Pricing;
using DealFlow.Application.Rules;
using DealFlow.Application.Services;
using DealFlow.Domain;

namespace DealFlow.Api;

public record LoginRequest(string Email, string Password);
public record LoginResponse(string Token, UserDto User);
public record UserDto(int Id, string Email, string DisplayName, string Role, string? CompanyCode, string? Title);

public record CaseListItem(int Id, string CaseNo, string CompanyCode, string ClientCompany, string ContactName, string Owner,
    string Stage, string Status, DateOnly CreatedOn, DateOnly? FirstContactOn, bool IsLegacy, int MissingCount, int ConflictCount, int AlertCount, string? LatestQuote);

public record FieldDto(string Code, string Name, string Dimension, string Type, string Unit, List<string> Options, bool Required, string LeadElement, string Note,
    string? Value, string Display, bool IsFuzzy, string Source, string Quote, bool EditedBySales);

public record QuoteDto(int Id, string QuoteNo, DateOnly QuoteDate, DateOnly ValidUntil, string Status, bool IsLegacy,
    long Price, long SuggestedPrice, long FloorPrice, long Cost, long Management, decimal Margin, long TaxIncluded, bool IsManualPrice,
    string BudgetHint, List<string> RequiredApprovals, List<ApprovalDto> Approvals, List<PricedItem> Items, ScopeResult Scope,
    DateOnly? SentOn, string LegacyApproval, List<string> ApprovalReasons);

public record ApprovalDto(string Level, string ApproverName, DateTime At, long PriceAtApproval, bool StillValid);

public record FollowUpDto(int Id, DateOnly SentOn, DateOnly? RepliedOn, DateOnly Due, string State, bool IsLegacy);

public record CaseDetail(CaseListItem Summary, string ContactEmail, string ContactPhone, string Industry, bool RequirementConfirmed,
    string? RequirementConfirmedBy, bool ScopeConfirmedByClient, string? LostReason, string Remarks,
    List<FieldDto> Fields, List<string> MissingFields, List<string> MissingLeadElements, List<CaseConflict> Conflicts, List<CaseFlag> Flags,
    List<StageHistory> History, List<FollowUpDto> FollowUps, List<QuoteDto> Quotes, List<Source> Sources, List<string> AdvanceBlockers, string? NextStage);

public record UpdateFieldRequest(string Code, string Value);
public record ReasonRequest(string Reason);
public record PriceRequest(long Price);
public record ApproveRequest(string Level);
public record ReplyRequest(int FollowUpId, DateOnly RepliedOn);

public static class Map
{
    public static UserDto User(AppUser u) => new(u.Id, u.Email, u.DisplayName, u.Role, u.Staff?.CompanyCode, u.Staff?.Title);

    public static CaseListItem Item(Case c, IndustryConfig cfg) => new(
        c.Id, c.CaseNo, c.CompanyCode, c.ClientCompany, c.ContactName, c.Owner?.Name ?? "", c.Stage, c.Status, c.CreatedOn, c.FirstContactOn, c.IsLegacy,
        c.IsLegacy ? 0 : CaseService.MissingRequired(c, cfg).Count, c.Conflicts.Count,
        c.Flags.Count(f => !f.Resolved && f.Type is FlagTypes.Anomaly or FlagTypes.Suspicious or FlagTypes.ContactChange),
        c.Quotes.OrderByDescending(q => q.Id).FirstOrDefault() is { } q ? $"{q.QuoteNo}（{q.Status}）" : null);

    public static QuoteDto Quote(Quote q, CompanyRules rules) => new(
        q.Id, q.QuoteNo, q.QuoteDate, q.ValidUntil, q.Status, q.IsLegacy, q.Price, q.SuggestedPrice, q.FloorPrice, q.Cost, q.Management,
        q.Margin, q.TaxIncluded, q.IsManualPrice, q.BudgetHint,
        q.RequiredApprovals.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(),
        q.Approvals.Select(a => new ApprovalDto(a.Level, a.ApproverName, a.At, a.PriceAtApproval, a.PriceAtApproval == q.Price)).ToList(),
        JsonSerializer.Deserialize<List<PricedItem>>(q.ItemsJson) ?? new(),
        JsonSerializer.Deserialize<ScopeResult>(q.ScopeJson) ?? new(new(), new()),
        q.SentOn, q.LegacyApproval, q.IsLegacy ? new() : ApprovalPolicy.Reasons(q.Margin, q.TaxIncluded, rules));
}
