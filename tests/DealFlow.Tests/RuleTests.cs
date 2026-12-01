using DealFlow.Application.Cases;
using DealFlow.Application.Config;
using DealFlow.Application.Extraction;
using DealFlow.Application.Pricing;
using DealFlow.Application.Rules;
using DealFlow.Domain;
using DealFlow.Infrastructure.Excel;
using DealFlow.Infrastructure.Materials;
using Xunit;

namespace DealFlow.Tests;

public class RuleTests
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "data", "config"))) d = d.Parent;
        return Path.Combine(d!.FullName, "data");
    }
    static readonly ConfigLoader Loader = new(Root);
    static readonly CompanyRules Rules = Loader.LoadRules();

    [Fact]
    public void Formula_supports_spec_syntax()
    {
        var env = new Dictionary<string, object?> { ["guests"] = 180m, ["outdoor"] = 1m, ["grade"] = "中", ["a"] = new DateOnly(2026, 11, 2), ["b"] = new DateOnly(2026, 12, 1) };
        Assert.Equal(1m, FormulaEngine.EvaluateNumber("if(guests <= 200, 1, if(guests <= 800, 2, 3))", env));
        Assert.Equal(5m, FormulaEngine.EvaluateNumber("ceil(4.2)", env));
        Assert.Equal(5m, FormulaEngine.EvaluateNumber("round(4.5)", env));
        Assert.Equal(29m, FormulaEngine.EvaluateNumber("days_between(a, b)", env));
        Assert.Equal(1.1m, FormulaEngine.EvaluateNumber("if(outdoor == 1, 1.1, 1)", env));
        Assert.Equal(1m, FormulaEngine.EvaluateNumber("grade == \"中\"", env));
        Assert.Throws<FormulaException>(() => FormulaEngine.Evaluate("__import__(1)", env));
    }

    /// <summary>試算說明 v1.0 算例 A：活動製作。</summary>
    [Fact]
    public void Example_A_event()
    {
        var cfg = Loader.LoadIndustry("產業設定_活動製作.xlsx");
        var r = PricingService.Calculate(cfg, Rules, new Dictionary<string, string>
        {
            ["guests"] = "180", ["outdoor"] = "0", ["need_sound"] = "1", ["need_light"] = "1", ["need_stage"] = "0",
            ["extra_halfdays"] = "0", ["exec_days"] = "1",
        });
        Assert.Equal(new long[] { 8000, 12000, 0, 15000, 10000, 5550 }, r.Items.Select(i => i.Amount).ToArray());
        Assert.Equal(50550, r.Cost);
        Assert.Equal(6066, r.Management);
        Assert.Equal(80880, r.SuggestedPrice);
        Assert.Equal(69044, r.FloorPrice);
        Assert.Equal(84924, r.TaxIncluded);
        Assert.Equal(0.30m, Math.Round(r.Margin, 2));
    }

    /// <summary>試算說明 v1.0 算例 B：裝潢。</summary>
    [Fact]
    public void Example_B_renovation()
    {
        var cfg = Loader.LoadIndustry("產業設定_裝潢.xlsx");
        var r = PricingService.Calculate(cfg, Rules, new Dictionary<string, string>
        {
            ["site_type"] = "辦公室", ["total_ping"] = "12", ["demo_ping"] = "0", ["elec_ping"] = "12", ["wood_ping"] = "6", ["paint_ping"] = "12",
            ["material_grade"] = "中", ["with_design"] = "1", ["start_date"] = "2026-11-02", ["target_finish_date"] = "2026-12-01",
        });
        Assert.Equal(new long[] { 36000, 0, 71760, 71760, 26910 }, r.Items.Select(i => i.Amount).ToArray());
        Assert.Equal(206430, r.Cost);
        Assert.Equal(20643, r.Management);
        Assert.Equal(302764, r.SuggestedPrice);
        Assert.Equal(267145, r.FloorPrice);
        Assert.Equal(317902, r.TaxIncluded);
    }

    [Fact]
    public void Quote_items_never_show_unit_prices()
    {
        var cfg = Loader.LoadIndustry("產業設定_客服委外.xlsx");
        var r = PricingService.Calculate(cfg, Rules, new Dictionary<string, string>
        {
            ["service_hours"] = "每日12小時", ["contract_months"] = "12", ["channel"] = "電話+文字", ["outbound"] = "0",
            ["peak_calls_per_hour"] = "100", ["avg_handle_min"] = "5",
        });
        Assert.All(r.Items, i => Assert.DoesNotContain("45,000", i.Description));
        Assert.Contains("客服人數 20", r.Items.First(i => i.Code == "agent_cost").Description);
    }

    /// <summary>逐字稿 [04:09]：10/9（國慶補假）寄出，從 10/12 開始算。</summary>
    [Fact]
    public void Workdays_skip_weekend_and_holiday()
    {
        var cal = new WorkdayCalendar(Rules.Holidays);
        Assert.Equal(new DateOnly(2026, 10, 12), cal.AddWorkdays(new DateOnly(2026, 10, 9), 1));
        Assert.Equal(new DateOnly(2026, 10, 14), cal.AddWorkdays(new DateOnly(2026, 10, 9), 3));
        Assert.Equal(new DateOnly(2026, 10, 13), cal.AddWorkdays(new DateOnly(2026, 10, 7), 3)); // 10/8, 10/12, 10/13
        var f = new FollowUp { SentOn = new DateOnly(2026, 10, 7) };
        Assert.Equal(FollowupState.Overdue, FollowupRules.Evaluate(f, 3, cal, new DateOnly(2026, 10, 14)).State);
    }

    /// <summary>逐字稿 [05:40][05:57]：低於底價不等於要總經理。</summary>
    [Fact]
    public void Approval_levels()
    {
        Assert.Equal(new[] { "業務主管" }, ApprovalPolicy.RequiredLevels(0.16m, 200_000, Rules));
        Assert.Contains("總經理", ApprovalPolicy.RequiredLevels(0.149m, 200_000, Rules));
        Assert.Contains("總經理", ApprovalPolicy.RequiredLevels(0.25m, 2_000_000, Rules));
        Assert.DoesNotContain("總經理", ApprovalPolicy.RequiredLevels(0.25m, 1_999_999, Rules));
        var mgr = new Staff { CompanyCode = "NX", Title = "業務主管" };
        Assert.True(ApprovalPolicy.CanApprove(mgr, "NX", "業務主管"));
        Assert.False(ApprovalPolicy.CanApprove(mgr, "LY", "業務主管"));
        Assert.False(ApprovalPolicy.CanApprove(null, "NX", "業務主管")); // 客戶自稱主管
    }

    [Fact]
    public void Repricing_invalidates_old_approval()
    {
        var q = new Quote { Price = 100, RequiredApprovals = "業務主管" };
        q.Approvals.Add(new Approval { Level = "業務主管", PriceAtApproval = 100 });
        Assert.True(ApprovalPolicy.IsFullyApproved(q));
        q.Price = 90;
        Assert.False(ApprovalPolicy.IsFullyApproved(q));
    }

    [Fact]
    public void Merge_prefers_email_then_newer_and_reports_conflicts()
    {
        var cfg = Loader.LoadIndustry("產業設定_活動製作.xlsx");
        var rec = new RawMaterial { Kind = "錄音", Date = new DateTime(2026, 10, 12), FileName = "rec" };
        var mail = new RawMaterial { Kind = "信", Date = new DateTime(2026, 10, 13), FileName = "mail" };
        var d = CaseBuilder.Group(new[]
        {
            (rec, new ExtractionResult { ClientCompany = "沐光科技股份有限公司", ContactEmail = "a@x.com", Fields = { ["guests"] = new ExtractedValue { Value = "350", Fuzzy = true } } }),
            (mail, new ExtractionResult { ClientCompany = "沐光科技", ContactEmail = "a@x.com", Fields = { ["guests"] = new ExtractedValue { Value = "420" } } }),
        }).Single();
        CaseBuilder.Merge(d, cfg, Rules);
        Assert.Equal("420", d.Chosen["guests"].Value);
        Assert.Single(d.Conflicts);
        Assert.Contains("budget", d.Missing);
        Assert.False(d.IsLead);
    }

    [Fact]
    public void Materials_filter_noise_and_duplicate_forwards()
    {
        var reader = new MaterialReader(Root, 2026);
        var (kept, ignored) = CaseBuilder.Filter(reader.ReadAll("霓汐活動製作"));
        Assert.Contains(ignored, i => i.Material.FileName == "信件_H8.eml" && i.Reason.Contains("電子報"));
        Assert.Contains(ignored, i => i.Material.FileName == "信件_G3.eml" && i.Reason.Contains("轉寄"));
        var (_, ig2) = CaseBuilder.Filter(reader.ReadAll("木七空間設計"));
        Assert.Contains(ig2, i => i.Material.FileName == "信件_M1.eml" && i.Reason.Contains("自動回覆"));
        Assert.DoesNotContain(kept, k => k.FileName == "信件_H8.eml");
    }
}
