using System.Text.Json;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Config;
using DealFlow.Application.Mail;
using DealFlow.Application.Pricing;
using DealFlow.Application.Rules;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Application.Services;

public class QuoteService(IAppDbContext db, IConfigProvider config, IClock clock, CaseService cases, IQuoteDocumentWriter writer)
{
    /// <summary>試算（不存檔），給畫面預覽與內部議價參考用。</summary>
    public async Task<PricingResult> PreviewAsync(int caseId, Actor actor, long? price = null, CancellationToken ct = default)
    {
        var c = await cases.LoadAsync(caseId, actor, ct);
        var cfg = await cases.ConfigForAsync(c.CompanyCode, ct);
        var missing = CaseService.MissingRequired(c, cfg);
        if (missing.Count > 0) throw new BusinessException("資料還不齊，不能試算：" + string.Join("、", missing.Select(m => cfg.Field(m)?.Name ?? m)));
        return PricingService.Calculate(cfg, config.LoadRules(), CaseService.Values(c), price);
    }

    /// <summary>建立報價草稿：需求單要業務確認過，且案件在「提案」階段（逐字稿 [03:35][06:39]）。</summary>
    public async Task<Quote> CreateAsync(int caseId, Actor actor, CancellationToken ct = default)
    {
        var c = await cases.LoadAsync(caseId, actor, ct);
        if (!actor.CanEdit(c.CompanyCode)) throw new BusinessException("沒有權限");
        if (!c.RequirementConfirmed) throw new BusinessException("需求單還沒經業務確認，不能算錢");
        if (c.Stage != Stages.Proposal) throw new BusinessException("要在「提案」階段才能出報價");
        var cfg = await cases.ConfigForAsync(c.CompanyCode, ct);
        var rules = config.LoadRules();
        var r = PricingService.Calculate(cfg, rules, CaseService.Values(c));

        foreach (var old in c.Quotes.Where(q => q.Status is QuoteStatuses.Draft or QuoteStatuses.PendingApproval or QuoteStatuses.Approved))
            old.Status = QuoteStatuses.Superseded;

        var datePart = clock.Today.ToString("yyMMdd");
        var prefix = $"Q-{c.CompanyCode}-{datePart}-";
        var seq = await db.Quotes.CountAsync(q => q.QuoteNo.StartsWith(prefix), ct) + 1;
        var q = new Quote
        {
            CaseId = c.Id, QuoteNo = $"{prefix}{seq:00}", QuoteDate = clock.Today, ValidUntil = clock.Today.AddDays(cfg.QuoteValidDays),
        };
        Fill(q, r, cfg, c, rules);
        c.Quotes.Add(q);
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = $"產生報價草稿 {q.QuoteNo}（建議報價 {q.Price:N0}）" });
        await db.SaveChangesAsync(ct);
        return q;
    }

    /// <summary>業務手動改價：重算毛利、重新套核准規則，舊的核准作廢（逐字稿 [05:07][06:07]）。</summary>
    public async Task<Quote> RepriceAsync(int quoteId, long price, Actor actor, CancellationToken ct = default)
    {
        if (price <= 0) throw new BusinessException("報價要大於 0");
        var (q, c) = await LoadQuoteAsync(quoteId, actor, ct);
        if (q.Status is QuoteStatuses.Sent or QuoteStatuses.Superseded) throw new BusinessException("已寄出或作廢的報價不能改，請重新產生");
        var cfg = await cases.ConfigForAsync(c.CompanyCode, ct);
        var rules = config.LoadRules();
        var r = PricingService.Calculate(cfg, rules, CaseService.Values(c), price);
        Fill(q, r, cfg, c, rules);
        q.IsManualPrice = price != r.SuggestedPrice;
        db.Approvals.RemoveRange(q.Approvals);
        q.Approvals.Clear();
        q.Status = QuoteStatuses.PendingApproval;
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = $"{q.QuoteNo} 改價為 {price:N0}，毛利率 {q.Margin:P1}，核准重來" });
        await db.SaveChangesAsync(ct);
        return q;
    }

    /// <summary>核准：核准人必須在人員名單、同公司、職務相符（逐字稿 [06:12]）。</summary>
    public async Task<Quote> ApproveAsync(int quoteId, string level, Actor actor, CancellationToken ct = default)
    {
        var (q, c) = await LoadQuoteAsync(quoteId, actor, ct);
        if (q.Status is not (QuoteStatuses.PendingApproval or QuoteStatuses.Approved)) throw new BusinessException($"這張報價目前是「{q.Status}」，不能核准");
        if (!q.RequiredApprovals.Split(',').Contains(level)) throw new BusinessException($"這張報價不需要「{level}」核准");
        if (!ApprovalPolicy.CanApprove(actor.Staff, c.CompanyCode, level))
            throw new BusinessException($"只有{c.CompanyCode}人員名單上的「{level}」可以核准");
        if (q.Approvals.Any(a => a.Level == level && a.PriceAtApproval == q.Price)) throw new BusinessException("已經核准過了");
        q.Approvals.Add(new Approval { Level = level, ApproverStaffId = actor.Staff!.Id, ApproverName = actor.Staff.Name, At = clock.Now, PriceAtApproval = q.Price });
        if (ApprovalPolicy.IsFullyApproved(q)) q.Status = QuoteStatuses.Approved;
        c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = $"{q.QuoteNo} {level}核准（{q.Price:N0}）" });
        await db.SaveChangesAsync(ct);
        return q;
    }

    /// <summary>產生報價單 docx 並放進寄件匣。沒核准不能寄（逐字稿 [05:40]）。</summary>
    public async Task<OutboxMail> PrepareSendAsync(int quoteId, Actor actor, CancellationToken ct = default)
    {
        var (q, c) = await LoadQuoteAsync(quoteId, actor, ct);
        if (!ApprovalPolicy.IsFullyApproved(q) || q.Status != QuoteStatuses.Approved)
            throw new BusinessException("報價還沒完成核准，不能寄出");
        if (string.IsNullOrEmpty(c.ContactEmail)) throw new BusinessException("沒有窗口信箱");
        var company = await db.TrialCompanies.FirstAsync(x => x.Code == c.CompanyCode, ct);
        var cfg = await cases.ConfigForAsync(c.CompanyCode, ct);
        var model = BuildDocument(q, c, company, cfg);
        q.DocumentPath = writer.Write(model);

        var body =
            $"{c.ContactName} 您好：\n\n感謝您的詢價。附件為「{c.ClientCompany}」的報價單（{q.QuoteNo}），" +
            $"報價有效期限至 {q.ValidUntil:yyyy-MM-dd}。\n\n" +
            $"報價金額（未稅）：{q.Price:N0} 元，含稅總價：{q.TaxIncluded:N0} 元。\n" +
            "包含與不包含的項目請見報價單；如有任何問題，歡迎直接回覆本信。\n\n" +
            $"{company.Name}\n{c.Owner?.Name}　{c.Owner?.Email}";
        var mail = new OutboxMail
        {
            Kind = "報價單", CompanyCode = c.CompanyCode, CaseId = c.Id, QuoteId = q.Id,
            OriginalTo = c.ContactEmail, OriginalCc = c.Owner?.Email ?? "",
            Subject = $"【{company.Name}】報價單 {q.QuoteNo}｜{c.ClientCompany}",
            Body = body, AttachmentPath = q.DocumentPath, CreatedAt = clock.Now,
        };
        db.Outbox.Add(mail);
        await db.SaveChangesAsync(ct);
        return mail;
    }

    public QuoteDocumentModel BuildDocument(Quote q, Case c, TrialCompany company, IndustryConfig cfg)
    {
        var items = JsonSerializer.Deserialize<List<PricedItem>>(q.ItemsJson) ?? new();
        var scope = JsonSerializer.Deserialize<ScopeResult>(q.ScopeJson) ?? new(new(), new());
        var model = new QuoteDocumentModel
        {
            IssuerName = company.Name, IssuerContact = c.Owner?.Email ?? "",
            QuoteNo = q.QuoteNo, QuoteDate = q.QuoteDate, ValidUntil = q.ValidUntil, ValidDays = cfg.QuoteValidDays,
            ClientCompany = c.ClientCompany, Contact = $"{c.ContactName}／{c.ContactEmail}",
            Sales = c.Owner is null ? "" : $"{c.Owner.Name}／{c.Owner.Email}",
            Items = items.Where(i => i.Amount > 0).Select(i => (i.Name, i.Description)).ToList(),
            PriceExTax = q.Price, TaxIncluded = q.TaxIncluded, Tax = q.TaxIncluded - q.Price,
            Included = scope.Included, Excluded = scope.Excluded,
            FileName = $"{q.QuoteNo}_{c.ClientCompany}.docx",
        };
        // 報價依據的需求摘要（不含窗口資料與預算）
        var values = c.Fields.ToDictionary(f => f.Code, f => f.Value);
        var summary = cfg.Fields
            .Where(f => f.Dimension is not ("基本" or "預算") && f.Type != "是否" && values.ContainsKey(f.Code) && values[f.Code].Length > 0)
            .Select(f => $"{f.Name} {FollowUpComposer.Display(f, values[f.Code])}");
        model.Remarks.Add("報價依據：" + string.Join("；", summary));
        var fuzzy = c.Fields.Where(f => f.IsFuzzy).Select(f => $"{cfg.Field(f.Code)?.Name}以「約 {FollowUpComposer.Display(cfg.Field(f.Code)!, f.Value)}」估算，若有變動將依實際需求調整").ToList();
        model.Remarks.AddRange(fuzzy);
        return model;
    }

    void Fill(Quote q, PricingResult r, IndustryConfig cfg, Case c, CompanyRules rules)
    {
        q.Cost = r.Cost; q.Management = r.Management; q.SuggestedPrice = r.SuggestedPrice; q.FloorPrice = r.FloorPrice;
        q.Price = r.Price; q.Margin = r.Margin; q.TaxIncluded = r.TaxIncluded;
        q.BudgetHint = r.BudgetHint + (r.BudgetGap is { } g ? $"（{(r.BudgetHint == "預算低於底價" ? "差額" : r.BudgetHint == "可議價空間" ? "空間" : "高出建議報價")} {g:N0} 元）" : "");
        q.ItemsJson = JsonSerializer.Serialize(r.Items);
        // 範圍：設定檔基本項目＋這案需求單特別講的（逐字稿 [04:31]）
        var inc = r.Scope.Included.ToList(); var exc = r.Scope.Excluded.ToList();
        foreach (var part in c.Remarks.Split('；', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("含：") && !inc.Contains(part[2..])) inc.Add(part[2..]);
            if (part.StartsWith("不含：") && !exc.Contains(part[3..])) exc.Add(part[3..]);
        }
        // 案件講得更具體的項目（例：「場地租金（客戶自付）」）取代設定檔的通用項目
        inc = Dedupe(inc); exc = Dedupe(exc);
        q.ScopeJson = JsonSerializer.Serialize(new ScopeResult(inc, exc));
        q.RequiredApprovals = string.Join(",", ApprovalPolicy.RequiredLevels(r.Margin, r.TaxIncluded, rules));
        q.Status = QuoteStatuses.PendingApproval;
    }

    static List<string> Dedupe(List<string> items) =>
        items.Where(g => !items.Any(s => s != g && s.StartsWith(g))).ToList();

    async Task<(Quote, Case)> LoadQuoteAsync(int quoteId, Actor actor, CancellationToken ct)
    {
        var q = await db.Quotes.Include(x => x.Approvals).FirstOrDefaultAsync(x => x.Id == quoteId, ct) ?? throw new BusinessException("找不到報價");
        var c = await cases.LoadAsync(q.CaseId, actor, ct);
        return (c.Quotes.First(x => x.Id == quoteId), c);
    }
}
