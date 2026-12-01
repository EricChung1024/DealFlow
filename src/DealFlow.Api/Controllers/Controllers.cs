using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Rules;
using DealFlow.Application.Security;
using DealFlow.Application.Services;
using DealFlow.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace DealFlow.Api.Controllers;

[ApiController]
[Authorize]
public abstract class AppController(IAppDbContext db) : ControllerBase
{
    protected IAppDbContext Db => db;

    protected async Task<Actor> ActorAsync()
    {
        var id = int.Parse(User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
        var u = await db.Users.Include(x => x.Staff).FirstOrDefaultAsync(x => x.Id == id) ?? throw new BusinessException("帳號不存在，請重新登入");
        return new Actor(u.Id, u.Staff?.Name ?? u.DisplayName, u.Role, u.Staff);
    }
}

[Route("api/auth")]
public class AuthController(IAppDbContext db, IConfiguration cfg) : AppController(db)
{
    [AllowAnonymous, HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req)
    {
        var u = await Db.Users.Include(x => x.Staff).FirstOrDefaultAsync(x => x.Email == req.Email.Trim().ToLower());
        if (u is null || !PasswordHasher.Verify(req.Password, u.PasswordHash)) return Unauthorized(new { message = "帳號或密碼錯誤" });
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg["Jwt:Key"]!));
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, u.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, u.Email),
            new(ClaimTypes.Role, u.Role),
        };
        if (u.Staff is not null) claims.Add(new Claim("company", u.Staff.CompanyCode));
        var token = new JwtSecurityToken(cfg["Jwt:Issuer"], cfg["Jwt:Issuer"], claims, expires: DateTime.UtcNow.AddHours(12),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new LoginResponse(new JwtSecurityTokenHandler().WriteToken(token), Map.User(u));
    }

    [AllowAnonymous, HttpGet("demo-users")]
    public async Task<IActionResult> DemoUsers([FromServices] IWebHostEnvironment env, [FromServices] IConfiguration cfg)
    {
        // 只在開發環境、或設定 DealFlow__ShowDemoUsers=true 的展示環境列出可登入的帳號，方便現場切換身分
        if (!env.IsDevelopment() && cfg["DealFlow:ShowDemoUsers"] != "true") return NotFound();
        var users = await Db.Users.Include(x => x.Staff).OrderBy(x => x.Staff == null ? "" : x.Staff.CompanyCode).ThenBy(x => x.Id).ToListAsync();
        return Ok(users.Select(Map.User));
    }

    [HttpGet("me")]
    public async Task<UserDto> Me()
    {
        var a = await ActorAsync();
        var u = await Db.Users.Include(x => x.Staff).FirstAsync(x => x.Id == a.UserId);
        return Map.User(u);
    }
}

[Route("api/meta")]
public class MetaController(IAppDbContext db, IConfigProvider config, IClock clock, IMailSender mail, IExtractor extractor) : AppController(db)
{
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var a = await ActorAsync();
        var companies = await Db.TrialCompanies.Where(c => a.IsAdmin || c.Code == a.Staff!.CompanyCode).ToListAsync();
        var rules = config.LoadRules();
        return Ok(new
        {
            today = clock.Today,
            companies,
            industryFiles = config.IndustryFiles(),
            mailConfigured = mail.IsConfigured,
            testInbox = mail.TestInbox,
            extractor = extractor.Name,
            rules = new { rules.GmMarginBelow, rules.GmTotalAtLeast, rules.TaxRate, rules.SourcePriority, holidays = rules.Holidays.OrderBy(d => d) },
        });
    }

    /// <summary>看某個產業設定檔讀進來的樣子（驗收換設定檔時用）。</summary>
    [HttpGet("industry/{file}")]
    public IActionResult Industry(string file) => Ok(config.LoadIndustry(Path.GetFileName(file)));
}

[Route("api/cases")]
public class CasesController(IAppDbContext db, CaseService cases, IConfigProvider config, IClock clock) : AppController(db)
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? company)
    {
        var a = await ActorAsync();
        var q = Db.Cases.Include(c => c.Owner).Include(c => c.Fields).Include(c => c.Conflicts).Include(c => c.Flags).Include(c => c.Quotes).AsSplitQuery().AsQueryable();
        if (!a.IsAdmin) q = q.Where(c => c.CompanyCode == a.Staff!.CompanyCode);
        if (!string.IsNullOrEmpty(company)) q = q.Where(c => c.CompanyCode == company);
        var list = await q.OrderByDescending(c => c.CreatedOn).ThenBy(c => c.CaseNo).ToListAsync();
        var cfgs = new Dictionary<string, Application.Config.IndustryConfig>();
        var result = new List<CaseListItem>();
        foreach (var c in list)
        {
            if (!cfgs.TryGetValue(c.CompanyCode, out var cfg)) cfgs[c.CompanyCode] = cfg = await cases.ConfigForAsync(c.CompanyCode);
            result.Add(Map.Item(c, cfg));
        }
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    public async Task<CaseDetail> Get(int id) => await Detail(id, await ActorAsync());

    async Task<CaseDetail> Detail(int id, Actor a)
    {
        var c = await cases.LoadAsync(id, a);
        var cfg = await cases.ConfigForAsync(c.CompanyCode);
        var rules = config.LoadRules();
        var cal = new WorkdayCalendar(rules.Holidays);
        var values = c.Fields.ToDictionary(f => f.Code);
        var fields = cfg.Fields.Select(f =>
        {
            values.TryGetValue(f.Code, out var v);
            return new FieldDto(f.Code, f.Name, f.Dimension, f.Type, f.Unit, f.Options, f.Required, f.LeadElement, f.Note,
                v?.Value, v is null ? "" : Application.Mail.FollowUpComposer.Display(f, v.Value), v?.IsFuzzy ?? false, v?.SourceFile ?? "", v?.Quote ?? "", v?.EditedBySales ?? false);
        }).ToList();
        var missing = c.IsLegacy ? new List<string>() : CaseService.MissingRequired(c, cfg);
        var leadMissing = cfg.Fields.Where(f => f.LeadElement.Length > 0 && missing.Contains(f.Code)).Select(f => f.LeadElement).Distinct().ToList();
        var followups = c.FollowUps.OrderBy(f => f.SentOn).Select(f =>
        {
            var (state, due) = FollowupRules.Evaluate(f, cfg.FollowupWorkdays, cal, clock.Today);
            var label = state switch { FollowupState.Replied => "已回覆", FollowupState.Overdue => "逾期未回", FollowupState.DueToday => "今天到期", _ => "等待回覆" };
            return new FollowUpDto(f.Id, f.SentOn, f.RepliedOn, due, label, f.IsLegacy);
        }).ToList();
        var blockers = StageMachine.BlockersToAdvance(c, missing.Select(m => cfg.Field(m)?.Name ?? m).ToList());
        var company = await Db.TrialCompanies.FirstAsync(x => x.Code == c.CompanyCode);
        return new CaseDetail(Map.Item(c, cfg), c.ContactEmail, c.ContactPhone, company.Industry, c.RequirementConfirmed, c.RequirementConfirmedBy,
            c.ScopeConfirmedByClient, c.LostReason, c.Remarks, fields, missing.Select(m => cfg.Field(m)?.Name ?? m).ToList(), leadMissing,
            c.Conflicts.ToList(), c.Flags.ToList(), c.History.OrderBy(h => h.At).ThenBy(h => h.Id).ToList(), followups,
            c.Quotes.OrderByDescending(q => q.Id).Select(q => Map.Quote(q, rules)).ToList(), c.Sources.OrderBy(s => s.Date).ToList(),
            blockers, StageMachine.Next(c.Stage));
    }

    [HttpPut("{id:int}/fields")]
    public async Task<CaseDetail> UpdateField(int id, UpdateFieldRequest req) { var a = await ActorAsync(); await cases.UpdateFieldAsync(id, req.Code, req.Value, a); return await Detail(id, a); }

    [HttpPost("{id:int}/confirm")]
    public async Task<CaseDetail> Confirm(int id) { var a = await ActorAsync(); await cases.ConfirmRequirementAsync(id, a); return await Detail(id, a); }

    [HttpPost("{id:int}/advance")]
    public async Task<CaseDetail> Advance(int id) { var a = await ActorAsync(); await cases.AdvanceAsync(id, a); return await Detail(id, a); }

    [HttpPost("{id:int}/scope-confirmed")]
    public async Task<CaseDetail> ScopeConfirmed(int id) { var a = await ActorAsync(); await cases.MarkScopeConfirmedAsync(id, a); return await Detail(id, a); }

    [HttpPost("{id:int}/won")]
    public async Task<CaseDetail> Won(int id) { var a = await ActorAsync(); await cases.MarkWonAsync(id, a); return await Detail(id, a); }

    [HttpPost("{id:int}/lost")]
    public async Task<CaseDetail> Lost(int id, ReasonRequest req) { var a = await ActorAsync(); await cases.CloseLostAsync(id, req.Reason, a); return await Detail(id, a); }

    [HttpPost("{id:int}/reply")]
    public async Task<CaseDetail> Reply(int id, ReplyRequest req) { var a = await ActorAsync(); await cases.RecordReplyAsync(id, req.FollowUpId, req.RepliedOn, a); return await Detail(id, a); }

    [HttpPost("{id:int}/flags/{flagId:int}/resolve")]
    public async Task<CaseDetail> ResolveFlag(int id, int flagId)
    {
        var a = await ActorAsync();
        var c = await cases.LoadAsync(id, a);
        if (!a.CanEdit(c.CompanyCode)) throw new BusinessException("沒有權限");
        var f = c.Flags.First(x => x.Id == flagId);
        f.Resolved = true;
        await Db.SaveChangesAsync();
        return await Detail(id, a);
    }
}

[Route("api/quotes")]
public class QuotesController(IAppDbContext db, QuoteService quotes, IConfigProvider config) : AppController(db)
{
    [HttpGet("preview/{caseId:int}")]
    public async Task<IActionResult> Preview(int caseId, [FromQuery] long? price) => Ok(await quotes.PreviewAsync(caseId, await ActorAsync(), price));

    [HttpPost("case/{caseId:int}")]
    public async Task<QuoteDto> Create(int caseId) => Map.Quote(await quotes.CreateAsync(caseId, await ActorAsync()), config.LoadRules());

    [HttpPut("{id:int}/price")]
    public async Task<QuoteDto> Reprice(int id, PriceRequest req) => Map.Quote(await quotes.RepriceAsync(id, req.Price, await ActorAsync()), config.LoadRules());

    [HttpPost("{id:int}/approve")]
    public async Task<QuoteDto> Approve(int id, ApproveRequest req) => Map.Quote(await quotes.ApproveAsync(id, req.Level, await ActorAsync()), config.LoadRules());

    [HttpPost("{id:int}/prepare-send")]
    public async Task<OutboxMail> PrepareSend(int id) => await quotes.PrepareSendAsync(id, await ActorAsync());

    [HttpGet("{id:int}/document")]
    public async Task<IActionResult> Document(int id)
    {
        var a = await ActorAsync();
        var q = await Db.Quotes.FirstOrDefaultAsync(x => x.Id == id) ?? throw new BusinessException("找不到報價");
        var c = await Db.Cases.FirstAsync(x => x.Id == q.CaseId);
        if (!a.CanSee(c.CompanyCode) || q.DocumentPath is null || !System.IO.File.Exists(q.DocumentPath)) return NotFound();
        return PhysicalFile(q.DocumentPath, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", Path.GetFileName(q.DocumentPath));
    }
}

[Route("api/outbox")]
public class OutboxController(IAppDbContext db, MailService mail) : AppController(db)
{
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var a = await ActorAsync();
        var q = Db.Outbox.AsQueryable();
        if (!a.IsAdmin) q = q.Where(m => m.CompanyCode == a.Staff!.CompanyCode);
        return Ok(await q.OrderBy(m => m.Status == MailStatuses.Sent).ThenByDescending(m => m.CreatedAt).ToListAsync());
    }

    [HttpPost("{id:int}/send")]
    public async Task<OutboxMail> Send(int id) => await mail.SendAsync(id, await ActorAsync());
}

[Route("api/reports")]
public class ReportsController(IAppDbContext db, ReportService reports) : AppController(db)
{
    [HttpGet("weekly/{company}")]
    public async Task<IActionResult> Weekly(string company, [FromQuery] DateOnly? to)
    {
        var a = await ActorAsync();
        if (!a.CanSee(company)) return Forbid();
        var r = await reports.BuildAsync(company, to);
        return Ok(new { report = r, html = ReportService.ToHtml(r) });
    }

    [HttpPost("weekly/{company}/queue")]
    public async Task<OutboxMail> Queue(string company)
    {
        var a = await ActorAsync();
        if (!a.CanEdit(company)) throw new BusinessException("沒有權限");
        return await reports.QueueAsync(company);
    }
}

[Route("api/admin")]
[Authorize(Roles = Roles.Admin)]
public class AdminController(IAppDbContext db, ImportService import, IConfiguration cfg) : AppController(db)
{
    /// <summary>清空並重新匯入設定檔、舊追蹤表與素材（展示用）。</summary>
    [HttpPost("reset-import")]
    public async Task<ImportSummary> ResetImport() => await import.ResetAndImportAsync(cfg["DealFlow:DemoPassword"] ?? "demo1234");
}

[Route("api/dashboard")]
public class DashboardController(IAppDbContext db, CaseService cases, IConfigProvider config, IClock clock) : AppController(db)
{
    /// <summary>儀表板數字：全部由資料庫現有案件、報價、追問算出，沒有另外存一份。</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? company)
    {
        var a = await ActorAsync();
        var q = Db.Cases.Include(c => c.Owner).Include(c => c.Quotes).Include(c => c.FollowUps).AsSplitQuery().AsQueryable();
        if (!a.IsAdmin) q = q.Where(c => c.CompanyCode == a.Staff!.CompanyCode);
        else if (!string.IsNullOrEmpty(company)) q = q.Where(c => c.CompanyCode == company);
        var all = await q.ToListAsync();
        var today = clock.Today;
        var cal = new WorkdayCalendar(config.LoadRules().Holidays);

        bool Closed(Case c) => c.Status is CaseStatuses.Won or CaseStatuses.Lost;
        var open = all.Where(c => !Closed(c)).ToList();
        var won = all.Count(c => c.Status == CaseStatuses.Won);
        var lost = all.Count(c => c.Status == CaseStatuses.Lost);
        var quotes = all.SelectMany(c => c.Quotes.Select(x => (Case: c, Quote: x))).Where(x => x.Quote.Status != QuoteStatuses.Superseded).ToList();

        // 逾期追問
        var cfgs = new Dictionary<string, Application.Config.IndustryConfig>();
        var overdue = new List<object>();
        foreach (var c in open)
        {
            if (!cfgs.TryGetValue(c.CompanyCode, out var cfg)) cfgs[c.CompanyCode] = cfg = await cases.ConfigForAsync(c.CompanyCode);
            foreach (var f in c.FollowUps.Where(x => x.RepliedOn is null))
            {
                var (state, due) = FollowupRules.Evaluate(f, cfg.FollowupWorkdays, cal, today);
                if (state is FollowupState.Overdue or FollowupState.DueToday)
                    overdue.Add(new { caseId = c.Id, c.CaseNo, c.ClientCompany, owner = c.Owner?.Name ?? "", due, state = state == FollowupState.Overdue ? "逾期" : "今天到期" });
            }
        }
        var expiring = quotes.Where(x => x.Quote.Status == QuoteStatuses.Sent && x.Case.Stage == Stages.Proposal && !Closed(x.Case))
            .Select(x =>
            {
                var cfg = cfgs[x.Case.CompanyCode];
                var until = x.Quote.ValidUntil == default ? x.Quote.QuoteDate.AddDays(cfg.QuoteValidDays) : x.Quote.ValidUntil;
                return (x, until, left: until.DayNumber - today.DayNumber, remind: cfg.QuoteRemindDays);
            })
            .Where(t => t.left <= t.remind).OrderBy(t => t.until)
            .Select(t => new { caseId = t.x.Case.Id, t.x.Case.CaseNo, t.x.Case.ClientCompany, owner = t.x.Case.Owner?.Name ?? "", t.x.Quote.QuoteNo, validUntil = t.until, price = t.x.Quote.Price, expired = t.left < 0 }).ToList();
        var pending = quotes.Where(x => x.Quote.Status is QuoteStatuses.PendingApproval).Select(x => new { caseId = x.Case.Id, x.Case.CaseNo, x.Case.ClientCompany, x.Quote.QuoteNo, price = x.Quote.Price }).ToList();

        // 每週報價金額（以報價日所屬週一分組）
        static DateOnly Monday(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        var trend = quotes.GroupBy(x => Monday(x.Quote.QuoteDate)).OrderBy(g => g.Key)
            .Select(g => new { week = g.Key, count = g.Count(), amount = g.Sum(x => x.Quote.Price) }).ToList();

        var sales = all.GroupBy(c => c.Owner?.Name ?? "未指派").Select(g => new
        {
            name = g.Key,
            open = g.Count(c => !Closed(c)),
            won = g.Count(c => c.Status == CaseStatuses.Won),
            lost = g.Count(c => c.Status == CaseStatuses.Lost),
            quoted = g.SelectMany(c => c.Quotes).Where(x => x.Status != QuoteStatuses.Superseded).Sum(x => x.Price),
        }).OrderByDescending(x => x.quoted).ToList();

        return Ok(new
        {
            today,
            kpi = new
            {
                open = open.Count,
                newThisWeek = all.Count(c => c.CreatedOn > today.AddDays(-7)),
                winRate = won + lost == 0 ? (double?)null : (double)won / (won + lost),
                won, lost,
                quotedAmount = quotes.Sum(x => x.Quote.Price),
                overdue = overdue.Count,
                pendingApproval = pending.Count,
                incomplete = open.Count(c => c.Status == CaseStatuses.Incomplete),
            },
            stages = Stages.Flow.Select(s => new { stage = s, count = open.Count(c => c.Stage == s) }),
            statuses = new[] { CaseStatuses.Incomplete, CaseStatuses.Lead, CaseStatuses.InProgress, CaseStatuses.Won, CaseStatuses.Lost }
                .Select(s => new { status = s, count = all.Count(c => c.Status == s) }),
            sales, trend, overdue, expiring, pending,
        });
    }
}
