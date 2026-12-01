using DealFlow.Application.Abstractions;
using DealFlow.Domain;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace DealFlow.Infrastructure.Mail;

public class SmtpOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromName { get; set; } = "業務案件系統（測試）";
    /// <summary>教學設定：所有信件一律改寄這個信箱。</summary>
    public string TestInbox { get; set; } = "";
    public string ArchiveDir { get; set; } = "";
}

/// <summary>
/// 用 SMTP 寄信（例如 Gmail 應用程式密碼）。帳密只從環境變數讀，不進版控。
/// 不管原收件人是誰，實際只寄到測試信箱，並在信件最上方註明原收件人。
/// </summary>
public class SmtpMailSender(SmtpOptions opt) : IMailSender
{
    public bool IsConfigured => !string.IsNullOrEmpty(opt.Host) && !string.IsNullOrEmpty(opt.User) && !string.IsNullOrEmpty(opt.TestInbox);
    public string? TestInbox => string.IsNullOrEmpty(opt.TestInbox) ? null : opt.TestInbox;

    public async Task<string> SendAsync(OutboxMail mail, CancellationToken ct = default)
    {
        var msg = Build(mail);
        if (!string.IsNullOrEmpty(opt.ArchiveDir))
        {
            Directory.CreateDirectory(opt.ArchiveDir);
            await msg.WriteToAsync(Path.Combine(opt.ArchiveDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{mail.Kind}_{mail.Id}.eml"), ct);
        }
        using var client = new SmtpClient();
        await client.ConnectAsync(opt.Host, opt.Port, opt.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        await client.AuthenticateAsync(opt.User, opt.Password, ct);
        await client.SendAsync(msg, ct);
        await client.DisconnectAsync(true, ct);
        return opt.TestInbox;
    }

    public MimeMessage Build(OutboxMail mail)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(opt.FromName, string.IsNullOrEmpty(opt.User) ? "noreply@example.com" : opt.User));
        msg.To.Add(MailboxAddress.Parse(opt.TestInbox));
        msg.Subject = "[測試] " + mail.Subject;
        var notice = $"（教學設定：本信原收件人 {mail.OriginalTo}{(string.IsNullOrEmpty(mail.OriginalCc) ? "" : $"，副本 {mail.OriginalCc}")}，已改寄測試信箱）";
        var builder = new BodyBuilder();
        if (mail.Kind == "週報") builder.HtmlBody = $"<p style=\"color:#7b8794;font-size:12px\">{System.Net.WebUtility.HtmlEncode(notice)}</p>" + mail.Body;
        else builder.TextBody = notice + "\n\n" + mail.Body;
        if (!string.IsNullOrEmpty(mail.AttachmentPath) && File.Exists(mail.AttachmentPath))
            builder.Attachments.Add(mail.AttachmentPath);
        msg.Body = builder.ToMessageBody();
        return msg;
    }
}

public class SystemClock(DateOnly? fixedToday) : IClock
{
    public DateOnly Today => fixedToday ?? DateOnly.FromDateTime(DateTime.Now);
    public DateTime Now => fixedToday is { } d ? d.ToDateTime(TimeOnly.FromDateTime(DateTime.Now)) : DateTime.Now;
}
