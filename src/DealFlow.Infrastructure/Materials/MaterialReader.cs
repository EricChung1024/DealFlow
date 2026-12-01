using System.Globalization;
using System.Text.RegularExpressions;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Extraction;
using MimeKit;

namespace DealFlow.Infrastructure.Materials;

/// <summary>
/// 讀 data/materials/{試用客戶}/ 下的 .eml 與 .txt。
/// 這一層只做「看得出來的」判斷：信件標頭、轉寄格式、錄音標頭、筆記檔名；不做內容理解。
/// </summary>
public partial class MaterialReader(string dataRoot, int noteYear) : IMaterialReader
{
    public IReadOnlyList<RawMaterial> ReadAll(string companyName)
    {
        var dir = Path.Combine(dataRoot, "materials", companyName);
        if (!Directory.Exists(dir)) return Array.Empty<RawMaterial>();
        var list = new List<RawMaterial>();
        foreach (var path in Directory.GetFiles(dir).OrderBy(p => p, StringComparer.Ordinal))
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".eml") list.Add(ReadEml(path, companyName));
            else if (ext == ".txt") list.Add(ReadText(path, companyName, noteYear));
        }
        return list.OrderBy(m => m.Date).ToList();
    }

    static RawMaterial ReadEml(string path, string company)
    {
        var msg = MimeMessage.Load(path);
        var from = msg.From.Mailboxes.FirstOrDefault();
        var m = new RawMaterial
        {
            CompanyName = company,
            FileName = Path.GetFileName(path),
            Kind = "信",
            Date = msg.Date.ToOffset(TimeSpan.FromHours(8)).DateTime,
            Text = msg.TextBody ?? "",
            FromName = from?.Name ?? "",
            FromEmail = from?.Address?.ToLowerInvariant() ?? "",
            ToEmail = msg.To.Mailboxes.FirstOrDefault()?.Address?.ToLowerInvariant() ?? "",
            Subject = msg.Subject ?? "",
        };
        // 電子報：有退訂標頭（逐字稿 [01:59]）
        m.IsNewsletter = msg.Headers.Contains("List-Unsubscribe");
        // 自動回覆：RFC 3834 Auto-Submitted 標頭，或主旨是「自動回覆」
        var auto = msg.Headers["Auto-Submitted"];
        m.IsAutoReply = (auto != null && !auto.Equals("no", StringComparison.OrdinalIgnoreCase))
                        || m.Subject.StartsWith("自動回覆") || m.Subject.StartsWith("Automatic reply", StringComparison.OrdinalIgnoreCase);

        // 內部轉寄：正文有「轉寄的郵件」分隔線；有效來源是裡面那封客戶原信
        var fw = ForwardMarker().Match(m.Text);
        if (fw.Success)
        {
            m.IsInternalForward = true;
            var inner = m.Text[(fw.Index + fw.Length)..];
            m.ForwardedBody = inner.Trim();
            var sender = Regex.Match(inner, @"寄件者[:：]\s*(.*?)\s*<([^>]+)>");
            if (sender.Success) { m.FromName = sender.Groups[1].Value.Trim(); m.FromEmail = sender.Groups[2].Value.ToLowerInvariant(); }
            var date = Regex.Match(inner, @"日期[:：]\s*(\d{4})年(\d{1,2})月(\d{1,2})日\s*(上午|下午)?\s*(\d{1,2}):(\d{2})");
            if (date.Success)
            {
                int hour = int.Parse(date.Groups[5].Value);
                if (date.Groups[4].Value == "下午" && hour < 12) hour += 12;
                m.Date = new DateTime(int.Parse(date.Groups[1].Value), int.Parse(date.Groups[2].Value), int.Parse(date.Groups[3].Value), hour, int.Parse(date.Groups[6].Value), 0);
            }
            m.RecordedBy = m.ToEmail; // 轉給誰，誰就是要跟的業務
        }
        return m;
    }

    static RawMaterial ReadText(string path, string company, int year)
    {
        var text = File.ReadAllText(path).TrimStart('﻿');
        var name = Path.GetFileNameWithoutExtension(path);
        var m = new RawMaterial { CompanyName = company, FileName = Path.GetFileName(path), Text = text };
        if (name.StartsWith("錄音"))
        {
            m.Kind = "錄音";
            var d = Regex.Match(text, @"錄音日期[:：]\s*(\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2})");
            if (d.Success) m.Date = DateTime.ParseExact(d.Groups[1].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            var who = Regex.Match(text, @"錄音者[:：]\s*([^\s（(]+)");
            if (who.Success) m.RecordedBy = who.Groups[1].Value;
        }
        else
        {
            m.Kind = "筆記";
            // 檔名：筆記_{業務}_{MMDD}；檔名沒有年份，用系統「今天」的年份
            var parts = name.Split('_');
            if (parts.Length >= 3)
            {
                m.RecordedBy = parts[1];
                var mmdd = parts[2];
                m.Date = new DateTime(year, int.Parse(mmdd[..2]), int.Parse(mmdd[2..4]), 12, 0, 0);
            }
        }
        return m;
    }

    [GeneratedRegex(@"-{3,}\s*轉寄的郵件\s*-{3,}")]
    private static partial Regex ForwardMarker();
}
