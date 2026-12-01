using System.Globalization;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Cases;
using DealFlow.Application.Config;
using DealFlow.Application.Extraction;
using DealFlow.Application.Mail;
using DealFlow.Application.Security;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Application.Services;

public class ImportSummary
{
    public int Companies { get; set; }
    public int LegacyCases { get; set; }
    public int Materials { get; set; }
    public int IgnoredMaterials { get; set; }
    public int NewCases { get; set; }
    public int Leads { get; set; }
    public int Incomplete { get; set; }
    public int FollowUpDrafts { get; set; }
    public List<string> Log { get; set; } = new();
}

/// <summary>
/// 把設定檔、舊追蹤表、素材整批讀進系統。
/// 展示用：清空後重匯，結果可重現。
/// </summary>
public class ImportService(IAppDbContext db, IConfigProvider config, IMaterialReader reader, IExtractor extractor, IClock clock)
{
    public async Task<ImportSummary> ResetAndImportAsync(string demoPassword, CancellationToken ct = default)
    {
        var sum = new ImportSummary();
        await ClearAsync(ct);
        var rules = config.LoadRules();
        var setup = config.LoadClients();

        db.TrialCompanies.AddRange(setup.Companies);
        db.Staff.AddRange(setup.Staff);
        await db.SaveChangesAsync(ct);

        // 帳號：每位人員一個（角色 Sales；核准權看人員名單的職務），另一個系統管理員
        db.Users.Add(new AppUser { Email = "admin@chihaya.example.com", DisplayName = "系統管理員（千早數位）", Role = Roles.Admin, PasswordHash = PasswordHasher.Hash(demoPassword) });
        foreach (var s in setup.Staff)
            db.Users.Add(new AppUser { Email = s.Email, DisplayName = $"{s.Name}（{s.Title}）", Role = Roles.Sales, StaffId = s.Id, PasswordHash = PasswordHasher.Hash(demoPassword) });
        await db.SaveChangesAsync(ct);
        sum.Companies = setup.Companies.Count;

        sum.LegacyCases = await ImportTrackingAsync(setup, ct);

        foreach (var company in setup.Companies)
        {
            var cfg = config.LoadIndustry(company.ConfigFile);
            await ImportMaterialsAsync(company, cfg, rules, setup, sum, ct);
        }
        await db.SaveChangesAsync(ct);
        return sum;
    }

    async Task ClearAsync(CancellationToken ct)
    {
        db.Outbox.RemoveRange(await db.Outbox.ToListAsync(ct));
        db.Approvals.RemoveRange(await db.Approvals.ToListAsync(ct));
        db.Quotes.RemoveRange(await db.Quotes.ToListAsync(ct));
        db.FollowUps.RemoveRange(await db.FollowUps.ToListAsync(ct));
        db.Sources.RemoveRange(await db.Sources.ToListAsync(ct));
        db.StageHistories.RemoveRange(await db.StageHistories.ToListAsync(ct));
        db.CaseFlags.RemoveRange(await db.CaseFlags.ToListAsync(ct));
        db.CaseConflicts.RemoveRange(await db.CaseConflicts.ToListAsync(ct));
        db.CaseFields.RemoveRange(await db.CaseFields.ToListAsync(ct));
        db.Cases.RemoveRange(await db.Cases.ToListAsync(ct));
        db.Users.RemoveRange(await db.Users.ToListAsync(ct));
        db.Staff.RemoveRange(await db.Staff.ToListAsync(ct));
        db.TrialCompanies.RemoveRange(await db.TrialCompanies.ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }

    async Task<int> ImportTrackingAsync(TrialClientSetup setup, CancellationToken ct)
    {
        int n = 0;
        foreach (var r in config.LoadTrackingRows())
        {
            var no = r.GetValueOrDefault("案件編號", "");
            if (string.IsNullOrEmpty(no)) continue;
            var company = setup.Companies.FirstOrDefault(c => c.Name == r.GetValueOrDefault("試用客戶")) ?? setup.Companies.First(c => no.StartsWith(c.Code));
            var owner = setup.Staff.FirstOrDefault(s => s.CompanyCode == company.Code && s.Name == r.GetValueOrDefault("負責業務"));
            var c = new Case
            {
                CaseNo = no, CompanyCode = company.Code, IsLegacy = true,
                ClientCompany = r.GetValueOrDefault("客戶名稱", ""), ContactName = r.GetValueOrDefault("窗口姓名", ""),
                ContactEmail = r.GetValueOrDefault("窗口信箱", "").ToLowerInvariant(), OwnerStaffId = owner?.Id,
                Stage = r.GetValueOrDefault("階段", Stages.Feasibility), Status = r.GetValueOrDefault("狀態", CaseStatuses.InProgress),
                CreatedOn = D(r.GetValueOrDefault("建立日")) ?? clock.Today, UpdatedOn = D(r.GetValueOrDefault("最後更新日")) ?? clock.Today,
                Remarks = r.GetValueOrDefault("備註", ""),
                RequirementConfirmed = r.GetValueOrDefault("階段") != Stages.Feasibility,
            };
            c.FirstContactOn = c.CreatedOn;
            if (c.Status == CaseStatuses.Lost) c.LostReason = c.Remarks.Replace("未成交原因：", "");
            if (D(r.GetValueOrDefault("追問寄出日")) is { } fs)
                c.FollowUps.Add(new FollowUp { SentOn = fs, RepliedOn = D(r.GetValueOrDefault("追問回覆日")), IsLegacy = true, Items = c.Remarks });
            if (!string.IsNullOrEmpty(r.GetValueOrDefault("報價單號")))
            {
                var approval = r.GetValueOrDefault("核准狀態", "");
                var price = (long)decimal.Parse(r.GetValueOrDefault("報價金額（未稅）", "0"), CultureInfo.InvariantCulture);
                var sent = D(r.GetValueOrDefault("報價寄出日"));
                var q = new Quote
                {
                    QuoteNo = r["報價單號"], IsLegacy = true, Price = price, SuggestedPrice = price,
                    Margin = decimal.TryParse(r.GetValueOrDefault("毛利率"), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : 0,
                    QuoteDate = sent ?? c.CreatedOn, SentOn = sent, Status = sent is null ? QuoteStatuses.Draft : QuoteStatuses.Sent,
                    LegacyApproval = approval,
                };
                q.TaxIncluded = (long)Math.Round(price * 1.05m, MidpointRounding.AwayFromZero);
                c.Quotes.Add(q);
                // 舊資料異常：報價已寄卻沒有核准紀錄（逐字稿 [07:08]）
                if (sent is not null && (approval.Contains("未送核") || approval.Length == 0))
                    c.Flags.Add(new CaseFlag { Type = FlagTypes.Anomaly, Message = $"報價 {q.QuoteNo} 已在 {sent:MM/dd} 寄出，但沒有主管核准紀錄（違反「沒核准不能寄」）。請主管補核或撤回。", SourceFile = "案件追蹤表" });
            }
            // 舊資料異常：客戶已回覆但狀態沒更新
            if (c.FollowUps.Any(f => f.RepliedOn is not null) && c.Status == CaseStatuses.Incomplete)
                c.Flags.Add(new CaseFlag { Type = FlagTypes.Anomaly, Message = "客戶已回覆追問信，但案件還停在「待補資料」，請業務更新需求單。", SourceFile = "案件追蹤表" });
            db.Cases.Add(c);
            n++;
        }
        await db.SaveChangesAsync(ct);
        return n;
    }

    async Task ImportMaterialsAsync(TrialCompany company, IndustryConfig cfg, CompanyRules rules, TrialClientSetup setup, ImportSummary sum, CancellationToken ct)
    {
        var materials = reader.ReadAll(company.Name);
        sum.Materials += materials.Count;
        var (kept, ignored) = CaseBuilder.Filter(materials);
        sum.IgnoredMaterials += ignored.Count;
        var companyCases = await db.Cases.Include(c => c.FollowUps).Where(c => c.CompanyCode == company.Code).ToListAsync(ct);

        foreach (var ig in ignored)
        {
            var related = ig.RelatedEmail is null ? null : companyCases.FirstOrDefault(c => c.ContactEmail == ig.RelatedEmail);
            db.Sources.Add(new Source
            {
                CompanyCode = company.Code, FileName = ig.Material.FileName, Kind = ig.Material.Kind, Date = ig.Material.Date,
                IgnoredReason = ig.Reason, CaseId = related?.Id, Summary = ig.Material.Subject,
            });
            if (related is not null)
                db.CaseFlags.Add(new CaseFlag { CaseId = related.Id, Type = FlagTypes.Note, SourceFile = ig.Material.FileName,
                    Message = $"客戶寄來自動回覆（{ig.Material.Date:MM/dd}）：{FirstLine(ig.Material.Text)}。這不算客戶回覆。" });
            sum.Log.Add($"{company.Name}｜{ig.Material.FileName}：{ig.Reason}");
        }

        var extracted = new List<(RawMaterial, ExtractionResult)>();
        foreach (var m in kept)
        {
            var x = await extractor.ExtractAsync(m, cfg, ct);
            if (x is null) { sum.Log.Add($"{company.Name}｜{m.FileName}：沒有整理結果，略過"); continue; }
            extracted.Add((m, x));
        }

        var drafts = CaseBuilder.Group(extracted);
        int seq = companyCases.Count(c => c.CaseNo.StartsWith($"{company.Code}-{clock.Today:yyMM}-"));
        foreach (var d in drafts)
        {
            CaseBuilder.Merge(d, cfg, rules);
            // 是不是舊案的新資料？
            var existing = companyCases.FirstOrDefault(c => CaseBuilder.MatchesCompany(c.ClientCompany, c.ContactEmail, d));
            if (existing is not null)
            {
                sum.Log.Add($"{company.Name}｜{d.ClientCompany}：歸到既有案件 {existing.CaseNo}（第一版只附上來源，不覆寫舊案欄位）");
                foreach (var (m, _) in d.Sources)
                    db.Sources.Add(new Source { CompanyCode = company.Code, FileName = m.FileName, Kind = m.Kind, Date = m.Date, CaseId = existing.Id, SalesName = m.RecordedBy });
                continue;
            }

            var owner = ResolveOwner(d, company, setup);
            var c = new Case
            {
                CaseNo = $"{company.Code}-{clock.Today:yyMM}-{++seq:000}",
                CompanyCode = company.Code, ClientCompany = d.ClientCompany, ContactName = d.ContactName,
                ContactEmail = d.ContactEmail, ContactPhone = d.ContactPhone, OwnerStaffId = owner?.Id,
                Stage = Stages.Feasibility, Status = d.IsLead ? CaseStatuses.Lead : CaseStatuses.Incomplete,
                CreatedOn = clock.Today, UpdatedOn = clock.Today, FirstContactOn = d.FirstContact,
                Remarks = string.Join("；", d.ScopeInclude.Select(s => "含：" + s).Concat(d.ScopeExclude.Select(s => "不含：" + s))),
            };
            foreach (var (code, ch) in d.Chosen)
                c.Fields.Add(new CaseField { Code = code, Value = ch.Value, IsFuzzy = ch.Fuzzy, SourceFile = ch.File, Quote = ch.Quote + (ch.Note.Length > 0 ? $"（{ch.Note}）" : "") });
            c.Conflicts.AddRange(d.Conflicts);
            c.Flags.AddRange(d.Flags);
            c.History.Add(new StageHistory { FromStage = "", ToStage = c.Stage, FromStatus = "", ToStatus = c.Status, By = "系統（素材整理）", At = clock.Now, Note = $"由 {d.Sources.Count} 份素材建立" });
            foreach (var (m, _) in d.Sources)
                c.Sources.Add(new Source { CompanyCode = company.Code, FileName = m.FileName, Kind = m.Kind, Date = m.Date, SalesName = m.RecordedBy });
            db.Cases.Add(c);
            await db.SaveChangesAsync(ct);
            sum.NewCases++;
            if (d.IsLead) sum.Leads++; else sum.Incomplete++;

            if (!d.IsLead)
            {
                if (string.IsNullOrEmpty(c.ContactEmail))
                {
                    db.CaseFlags.Add(new CaseFlag { CaseId = c.Id, Type = FlagTypes.Note, SourceFile = "系統",
                        Message = $"沒有窗口信箱，系統不能寄追問信（只寄登記窗口）。請業務打電話 {c.ContactPhone} 追問：" + string.Join("、", d.Missing.Select(x => cfg.Field(x)?.Name ?? x)) });
                }
                else
                {
                    var mail = FollowUpComposer.Compose(c, cfg, company, owner, d.Missing, c.Fields.Where(f => f.IsFuzzy).ToList());
                    mail.CreatedAt = clock.Now;
                    db.Outbox.Add(mail);
                    sum.FollowUpDrafts++;
                }
            }
        }
    }

    static Staff? ResolveOwner(CaseDraft d, TrialCompany company, TrialClientSetup setup)
    {
        var staff = setup.Staff.Where(s => s.CompanyCode == company.Code).ToList();
        Staff? Find(string key) => string.IsNullOrWhiteSpace(key) ? null :
            staff.FirstOrDefault(s => s.Email.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? staff.FirstOrDefault(s => s.Name == key)
            ?? staff.FirstOrDefault(s => s.Name.EndsWith(key));   // 筆記檔名只寫名字（冠宇 → 黃冠宇）
        // 明講交接的人優先
        var assigned = d.Sources.Select(s => s.X.AssignedSales).LastOrDefault(a => !string.IsNullOrEmpty(a));
        if (Find(assigned ?? "") is { } a) return a;
        foreach (var (m, _) in d.Sources.OrderBy(s => s.M.Date))
        {
            if (Find(m.RecordedBy) is { } r) return r;
            if (m.Kind == "信" && Find(m.ToEmail) is { } t) return t;
        }
        return null;
    }

    static string FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("【")) ?? "";

    static DateOnly? D(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParse(s.Length >= 10 ? s[..10] : s, CultureInfo.InvariantCulture, out var d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial)) return DateOnly.FromDateTime(DateTime.FromOADate(serial));
        return null;
    }
}
