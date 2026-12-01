namespace DealFlow.Application.Abstractions;

/// <summary>報價單上會出現的資料。刻意不放成本、管理費、毛利率、底價（逐字稿 [04:59]）。</summary>
public class QuoteDocumentModel
{
    public string IssuerName { get; set; } = "";
    public string IssuerContact { get; set; } = "";
    public string QuoteNo { get; set; } = "";
    public DateOnly QuoteDate { get; set; }
    public DateOnly ValidUntil { get; set; }
    public int ValidDays { get; set; }
    public string ClientCompany { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Sales { get; set; } = "";
    public List<(string Name, string Description)> Items { get; set; } = new();
    public long PriceExTax { get; set; }
    public long Tax { get; set; }
    public long TaxIncluded { get; set; }
    public List<string> Included { get; set; } = new();
    public List<string> Excluded { get; set; } = new();
    public List<string> Remarks { get; set; } = new();
    public string FileName { get; set; } = "";
}
