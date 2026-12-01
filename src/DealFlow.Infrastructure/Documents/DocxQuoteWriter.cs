using DealFlow.Application.Abstractions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace DealFlow.Infrastructure.Documents;

/// <summary>
/// 照試用客戶現用的「報價單範本.docx」填資料，保留原本格式。
/// 範本最後一句「報價單不得出現成本…」是給填表人看的提醒，產出時移除。
/// </summary>
public class DocxQuoteWriter(string templatePath, string outputDir) : IQuoteDocumentWriter
{
    public string Write(QuoteDocumentModel m)
    {
        Directory.CreateDirectory(outputDir);
        var path = Path.Combine(outputDir, Safe(m.FileName));
        File.Copy(templatePath, path, overwrite: true);
        using var doc = WordprocessingDocument.Open(path, true);
        var body = doc.MainDocumentPart!.Document.Body!;

        // 抬頭
        var header = body.Elements<Paragraph>().First(p => p.InnerText.Contains("〔公司名稱〕"));
        SetText(header, $"{m.IssuerName}｜業務聯絡：{m.IssuerContact}");

        var tables = body.Elements<Table>().ToList();
        // 表 1：基本資料
        var info = new Dictionary<string, string>
        {
            ["報價單號"] = m.QuoteNo, ["報價日"] = m.QuoteDate.ToString("yyyy-MM-dd"), ["有效期限"] = m.ValidUntil.ToString("yyyy-MM-dd"),
            ["客戶名稱"] = m.ClientCompany, ["窗口"] = m.Contact, ["負責業務"] = m.Sales,
        };
        foreach (var row in tables[0].Elements<TableRow>())
        {
            var cells = row.Elements<TableCell>().ToList();
            if (cells.Count >= 2 && info.TryGetValue(cells[0].InnerText.Trim(), out var v)) SetCell(cells[1], v);
        }
        // 表 2：項目明細（只有數量與說明，沒有單項金額：單項金額就是成本）
        var itemRows = tables[1].Elements<TableRow>().ToList();
        var templateRow = itemRows[1];
        foreach (var r in itemRows.Skip(1)) r.Remove();
        foreach (var (name, desc) in m.Items)
        {
            var nr = (TableRow)templateRow.CloneNode(true);
            var cells = nr.Elements<TableCell>().ToList();
            SetCell(cells[0], name); SetCell(cells[1], desc);
            tables[1].AppendChild(nr);
        }
        // 表 3：金額
        foreach (var row in tables[2].Elements<TableRow>())
        {
            var cells = row.Elements<TableCell>().ToList();
            var label = cells[0].InnerText.Trim();
            if (label.StartsWith("未稅合計")) SetCell(cells[1], m.PriceExTax.ToString("N0"));
            else if (label.StartsWith("營業稅")) SetCell(cells[1], m.Tax.ToString("N0"));
            else if (label.StartsWith("含稅總價")) SetCell(cells[1], m.TaxIncluded.ToString("N0"));
        }
        // 範圍包含／不包含
        FillList(body, "範圍包含", m.Included);
        FillList(body, "範圍不包含", m.Excluded);
        // 備註
        var note = body.Elements<Paragraph>().First(p => p.InnerText.Contains("日內有效"));
        SetText(note, $"本報價單自報價日起 {m.ValidDays} 日內有效（至 {m.ValidUntil:yyyy-MM-dd}）。");
        var anchor = note;
        foreach (var line in m.Remarks.Prepend("金額以新台幣計，未稅合計另加 5% 營業稅。"))
        {
            var p = (Paragraph)note.CloneNode(true);
            SetText(p, line);
            anchor.InsertAfterSelf(p);
            anchor = p;
        }
        doc.MainDocumentPart.Document.Save();
        return path;
    }

    static void FillList(Body body, string heading, List<string> items)
    {
        var h = body.Elements<Paragraph>().First(p => p.InnerText.Trim() == heading);
        var placeholders = new List<Paragraph>();
        var next = h.NextSibling<Paragraph>();
        while (next is not null && next.InnerText.Trim() == "〔項目〕") { placeholders.Add(next); next = next.NextSibling<Paragraph>(); }
        var proto = placeholders.First();
        var anchor = (OpenXmlElement)h;
        foreach (var it in items.Count > 0 ? items : new List<string> { "（無）" })
        {
            var p = (Paragraph)proto.CloneNode(true);
            SetText(p, "・" + it);
            anchor.InsertAfterSelf(p);
            anchor = p;
        }
        foreach (var p in placeholders) p.Remove();
    }

    static void SetCell(TableCell cell, string text)
    {
        var p = cell.Elements<Paragraph>().First();
        foreach (var extra in cell.Elements<Paragraph>().Skip(1).ToList()) extra.Remove();
        SetText(p, text);
    }

    /// <summary>保留第一個 run 的格式，換掉文字；範本裡藍字（要填的欄位）改回黑字。</summary>
    static void SetText(Paragraph p, string text)
    {
        var runs = p.Elements<Run>().ToList();
        var first = runs.FirstOrDefault();
        foreach (var r in runs.Skip(1)) r.Remove();
        if (first is null) { first = new Run(); p.AppendChild(first); }
        foreach (var t in first.Elements<Text>().ToList()) t.Remove();
        var color = first.RunProperties?.GetFirstChild<Color>();
        color?.Remove();
        first.AppendChild(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
    }

    static string Safe(string name) => string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
}
