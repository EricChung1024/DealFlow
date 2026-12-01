using DealFlow.Application.Abstractions;
using DealFlow.Application.Mail;
using DealFlow.Application.Rules;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Application.Services;

public class MailService(IAppDbContext db, IMailSender sender, IClock clock, IQuoteDocumentWriter writer, QuoteService quotes, CaseService cases)
{
    /// <summary>寄出寄件匣裡的一封信。寄出前再檢查一次權限、核准、外洩。</summary>
    public async Task<OutboxMail> SendAsync(int mailId, Actor actor, CancellationToken ct = default)
    {
        var mail = await db.Outbox.FirstOrDefaultAsync(m => m.Id == mailId, ct) ?? throw new BusinessException("找不到信件");
        if (!actor.CanEdit(mail.CompanyCode)) throw new BusinessException("沒有權限寄這封信");
        if (mail.Status == MailStatuses.Sent) throw new BusinessException("這封已經寄過了");
        if (!sender.IsConfigured) throw new BusinessException("還沒設定寄信（SMTP 與測試信箱），信件留在寄件匣");

        Case? c = mail.CaseId is null ? null : await cases.LoadAsync(mail.CaseId.Value, actor, ct);
        Quote? q = null;
        if (mail.Kind == "報價單")
        {
            q = c!.Quotes.First(x => x.Id == mail.QuoteId);
            if (!ApprovalPolicy.IsFullyApproved(q)) throw new BusinessException("報價核准不齊（或改價後核准已作廢），不能寄");
        }
        if (c is not null && !string.Equals(mail.OriginalTo, c.ContactEmail, StringComparison.OrdinalIgnoreCase))
            throw new BusinessException("收件人不是案件登記的窗口信箱，系統不寄（逐字稿 [03:28][07:54]）");

        // 外洩檢查：不能有別家客戶名稱；給客戶的信不能有內部用語
        var others = await db.Cases.Where(x => mail.CaseId == null ? x.CompanyCode != mail.CompanyCode : x.Id != mail.CaseId)
            .Select(x => x.ClientCompany).ToListAsync(ct);
        if (c is not null) others = others.Where(n => !string.Equals(n, c.ClientCompany, StringComparison.Ordinal)).ToList();
        var text = mail.Subject + "\n" + mail.Body;
        if (q is not null)
        {
            var company = await db.TrialCompanies.FirstAsync(x => x.Code == c!.CompanyCode, ct);
            var model = quotes.BuildDocument(q, c!, company, await cases.ConfigForAsync(c!.CompanyCode, ct));
            text += "\n" + string.Join("\n", model.Items.Select(i => i.Name + " " + i.Description)) + string.Join("\n", model.Included.Concat(model.Excluded).Concat(model.Remarks));
        }
        var problems = LeakGuard.Check(text, others, checkInternalWords: mail.Kind != "週報");
        if (problems.Count > 0)
        {
            mail.Status = MailStatuses.Blocked;
            mail.Error = string.Join("；", problems);
            await db.SaveChangesAsync(ct);
            throw new BusinessException("寄出前檢查沒過，已攔截：" + mail.Error);
        }

        try
        {
            mail.ActualTo = await sender.SendAsync(mail, ct);
            mail.Status = MailStatuses.Sent;
            mail.SentAt = clock.Now;
            mail.Error = null;
        }
        catch (Exception ex)
        {
            mail.Status = MailStatuses.Failed;
            mail.Error = ex.Message;
            await db.SaveChangesAsync(ct);
            throw new BusinessException("寄送失敗：" + ex.Message);
        }

        if (c is not null)
        {
            if (mail.Kind == "追問信")
                c.FollowUps.Add(new FollowUp { CaseId = c.Id, SentOn = clock.Today, Items = mail.Subject, OutboxMailId = mail.Id });
            if (q is not null) { q.Status = QuoteStatuses.Sent; q.SentOn = clock.Today; }
            c.History.Add(new StageHistory { FromStage = c.Stage, ToStage = c.Stage, FromStatus = c.Status, ToStatus = c.Status, By = actor.Name, At = clock.Now, Note = $"寄出{mail.Kind}（原收件人 {mail.OriginalTo}，教學設定改寄 {mail.ActualTo}）" });
            c.UpdatedOn = clock.Today;
        }
        await db.SaveChangesAsync(ct);
        return mail;
    }
}
