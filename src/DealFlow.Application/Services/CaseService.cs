using DealFlow.Application.Abstractions;
using DealFlow.Application.Config;
using DealFlow.Application.Rules;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Application.Services;

public class BusinessException(string message) : Exception(message);

/// <summary>目前登入的人。核准權看人員名單的職務，不看 JWT 角色。</summary>
public record Actor(int UserId, string Name, string Role, Staff? Staff)
{
    public bool IsAdmin => Role == Roles.Admin;
    public bool CanSee(string companyCode) => IsAdmin || Staff?.CompanyCode == companyCode;
    public bool CanEdit(string companyCode) => Role != Roles.Viewer && (IsAdmin || Staff?.CompanyCode == companyCode);
}

public class CaseService(IAppDbContext db, IConfigProvider config, IClock clock)
{
    public async Task<Case> LoadAsync(int id, Actor actor, CancellationToken ct = default)
    {
        var c = await db.Cases
            .Include(x => x.Owner).Include(x => x.Fields).Include(x => x.Conflicts).Include(x => x.Flags)
            .Include(x => x.History).Include(x => x.FollowUps).Include(x => x.Sources)
            .Include(x => x.Quotes).ThenInclude(q => q.Approvals)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new BusinessException("找不到案件");
        if (!actor.CanSee(c.CompanyCode)) throw new BusinessException("你沒有這家公司的權限");
        return c;
    }

    public async Task<IndustryConfig> ConfigForAsync(string companyCode, CancellationToken ct = default)
    {
        var company = await db.TrialCompanies.FirstAsync(c => c.Code == companyCode, ct);
        return config.LoadIndustry(company.ConfigFile);
    }

    public static Dictionary<string, string> Values(Case c) => c.Fields.ToDictionary(f => f.Code, f => f.Value);

    public static List<string> MissingRequired(Case c, IndustryConfig cfg)
    {
        var v = Values(c);
        return cfg.Fields.Where(f => (f.Required || f.LeadElement.Length > 0) && string.IsNullOrWhiteSpace(v.GetValueOrDefault(f.Code))).Select(f => f.Code).ToList();
    }

    /// <summary>業務手動修改需求單欄位（例如客戶回信補資料）。改了就要重新確認。</summary>
    public async Task<Case> UpdateFieldAsync(int id, string code, string value, Actor actor, CancellationToken ct = default)
    {
        var c = await LoadAsync(id, actor, ct);
        if (!actor.CanEdit(c.CompanyCode)) throw new BusinessException("沒有修改權限");
        var cfg = await ConfigForAsync(c.CompanyCode, ct);
        var def = cfg.Field(code) ?? throw new BusinessException($"設定檔沒有欄位 {code}");
        try { Pricing.PricingService.ConvertValue(def, value); }
        catch { throw new BusinessException($"「{def.Name}」的格式不對（{def.Type}）"); }
        if (def.Options.Count > 0 && !string.IsNullOrWhiteSpace(value) && def.Type == "選項" && !def.Options.Contains(value.Trim()))
            throw new BusinessException($"「{def.Name}」只能選：{string.Join("／", def.Options)}");

        var f = c.Fields.FirstOrDefault(x => x.Code == code);
        if (f is null) { f = new CaseField { CaseId = c.Id, Code = code }; c.Fields.Add(f); }
        var old = f.Value;
        f.Value = value.Trim(); f.IsFuzzy = false; f.EditedBySales = true; f.SourceFile = $"業務修改（{actor.Name}）"; f.Quote = old.Length > 0 ? $"原值：{old}" : "";
        if (code == "contact_email" && !string.Equals(old, value, StringComparison.OrdinalIgnoreCase))
            c.ContactEmail = value.Trim().ToLowerInvariant();
        if (code == "contact_name") c.ContactName = value.Trim();
        if (code == "contact_phone") c.ContactPhone = value.Trim();
        if (code == "client_company") c.ClientCompany = value.Trim();
        if (c.RequirementConfirmed && c.Stage == Stages.Feasibility) c.RequirementConfirmed = false;
        RefreshStatus(c, cfg, actor.Name);
        c.UpdatedOn = clock.Today;
        await db.SaveChangesAsync(ct);
        return c;
    }

    /// <summary>可行性評估階段：三要素＋必填齊了就是線索，否則待補資料。</summary>
    public void RefreshStatus(Case c, IndustryConfig cfg, string by)
    {
        if (c.Stage != Stages.Feasibility || c.Status is CaseStatuses.Lost or CaseStatuses.Won) return;
        var newStatus = MissingRequired(c, cfg).Count == 0 ? CaseStatuses.Lead : CaseStatuses.Incomplete;
        if (newStatus != c.Status)
        {
            c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = newStatus, By = by, At = clock.Now, Note = "資料補齊狀態改變" });
            c.Status = newStatus;
        }
    }

    public async Task<Case> ConfirmRequirementAsync(int id, Actor actor, CancellationToken ct = default)
    {
        var c = await LoadAsync(id, actor, ct);
        if (!actor.CanEdit(c.CompanyCode)) throw new BusinessException("沒有權限");
        if (actor.Staff is null) throw new BusinessException("需求單要由業務確認（請用業務帳號）");
        var cfg = await ConfigForAsync(c.CompanyCode, ct);
        var missing = MissingRequired(c, cfg);
        if (missing.Count > 0) throw new BusinessException("還缺：" + string.Join("、", missing.Select(m => cfg.Field(m)?.Name ?? m)));
        c.RequirementConfirmed = true;
        c.RequirementConfirmedBy = actor.Name;
        c.RequirementConfirmedAt = clock.Now;
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = "業務確認需求單" });
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<Case> AdvanceAsync(int id, Actor actor, CancellationToken ct = default)
    {
        var c = await LoadAsync(id, actor, ct);
        if (!actor.CanEdit(c.CompanyCode)) throw new BusinessException("沒有權限");
        var cfg = await ConfigForAsync(c.CompanyCode, ct);
        var blockers = StageMachine.BlockersToAdvance(c, MissingRequired(c, cfg).Select(m => cfg.Field(m)?.Name ?? m).ToList());
        if (blockers.Count > 0) throw new BusinessException("不能往下一階段：" + string.Join("；", blockers));
        var next = StageMachine.Next(c.Stage)!;
        Move(c, next, CaseStatuses.InProgress, actor.Name, "");
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<Case> MarkScopeConfirmedAsync(int id, Actor actor, CancellationToken ct = default)
    {
        var c = await LoadAsync(id, actor, ct);
        if (c.Stage != Stages.ScopeConfirm) throw new BusinessException("只有「範圍確認」階段可以標記");
        c.ScopeConfirmedByClient = true;
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = "業務標記客戶已確認範圍" });
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<Case> MarkWonAsync(int id, Actor actor, CancellationToken ct = default)
    {
        var c = await LoadAsync(id, actor, ct);
        if (c.Stage != Stages.Negotiation) throw new BusinessException("要在「議價」階段才能標記成交（不能跳階段）");
        Move(c, Stages.Contract, CaseStatuses.Won, actor.Name, "業務標記成交");
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<Case> CloseLostAsync(int id, string reason, Actor actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("結案要寫未成交原因");
        var c = await LoadAsync(id, actor, ct);
        if (!actor.CanEdit(c.CompanyCode)) throw new BusinessException("沒有權限");
        c.LostReason = reason;
        Move(c, c.Stage, CaseStatuses.Lost, actor.Name, "未成交：" + reason);
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<Case> RecordReplyAsync(int id, int followUpId, DateOnly repliedOn, Actor actor, CancellationToken ct = default)
    {
        var c = await LoadAsync(id, actor, ct);
        var f = c.FollowUps.FirstOrDefault(x => x.Id == followUpId) ?? throw new BusinessException("找不到這封追問");
        f.RepliedOn = repliedOn;
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = $"記錄客戶 {repliedOn:MM/dd} 回覆追問" });
        await db.SaveChangesAsync(ct);
        return c;
    }

    /// <summary>每次狀態改變都記：誰、何時、從哪到哪（逐字稿 [06:57]）。</summary>
    void Move(Case c, string toStage, string toStatus, string by, string note)
    {
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = toStage, FromStatus = c.Status, ToStatus = toStatus, By = by, At = clock.Now, Note = note });
        c.Stage = toStage; c.Status = toStatus; c.UpdatedOn = clock.Today;
    }
}
