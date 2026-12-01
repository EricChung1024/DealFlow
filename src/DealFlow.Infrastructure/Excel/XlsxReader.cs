using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace DealFlow.Infrastructure.Excel;

/// <summary>把 xlsx 的一個分頁讀成「表頭 → 值」的列。</summary>
public static class XlsxReader
{
    public static Dictionary<string, List<List<string>>> ReadAll(string path)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        var wbPart = doc.WorkbookPart!;
        var shared = wbPart.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>()
            .Select(s => s.InnerText).ToList() ?? new List<string>();
        var result = new Dictionary<string, List<List<string>>>();
        foreach (var sheet in wbPart.Workbook.Sheets!.Elements<Sheet>())
        {
            var part = (WorksheetPart)wbPart.GetPartById(sheet.Id!);
            var rows = new List<List<string>>();
            foreach (var row in part.Worksheet.Descendants<Row>())
            {
                var cells = new List<string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    int col = ColumnIndex(cell.CellReference?.Value ?? "A1");
                    while (cells.Count < col) cells.Add("");
                    cells.Add(CellText(cell, shared));
                }
                rows.Add(cells);
            }
            result[sheet.Name!.Value!] = rows;
        }
        return result;
    }

    /// <summary>找出含有 headerKey 的那一列當表頭，回傳之後每一列的字典。</summary>
    public static List<Dictionary<string, string>> Table(List<List<string>> rows, string headerKey)
    {
        int h = rows.FindIndex(r => r.Any(c => c.Trim() == headerKey));
        if (h < 0) return new();
        var header = rows[h].Select(c => c.Trim()).ToList();
        var list = new List<Dictionary<string, string>>();
        foreach (var r in rows.Skip(h + 1))
        {
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            var d = new Dictionary<string, string>();
            for (int i = 0; i < header.Count; i++)
                if (header[i].Length > 0) d[header[i]] = i < r.Count ? r[i].Trim() : "";
            list.Add(d);
        }
        return list;
    }

    static int ColumnIndex(string reference)
    {
        int n = 0;
        foreach (var ch in reference)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return n - 1;
    }

    static string CellText(Cell cell, List<string> shared)
    {
        var raw = cell.CellValue?.InnerText ?? cell.InnerText ?? "";
        if (cell.DataType?.Value == CellValues.SharedString && int.TryParse(raw, out var idx))
            return idx < shared.Count ? shared[idx] : "";
        if (cell.DataType?.Value == CellValues.InlineString) return cell.InlineString?.InnerText ?? "";
        if (cell.DataType?.Value == CellValues.Boolean) return raw == "1" ? "TRUE" : "FALSE";
        // 日期格式的數字：交給呼叫端判斷；這裡把整數小數統一成不帶多餘 0
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            return d.ToString(CultureInfo.InvariantCulture);
        return raw;
    }

    public static DateOnly? ParseDate(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParse(s.Length >= 10 ? s[..10] : s, CultureInfo.InvariantCulture, out var d)) return d;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
            return DateOnly.FromDateTime(DateTime.FromOADate(serial));
        return null;
    }
}
