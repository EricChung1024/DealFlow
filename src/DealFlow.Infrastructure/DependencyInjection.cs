using DealFlow.Application.Abstractions;
using DealFlow.Application.Services;
using DealFlow.Infrastructure.Data;
using DealFlow.Infrastructure.Documents;
using DealFlow.Infrastructure.Excel;
using DealFlow.Infrastructure.Mail;
using DealFlow.Infrastructure.Materials;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DealFlow.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// 連線字串、SMTP 帳密只從環境變數或使用者祕密讀（ConnectionStrings__Default、Smtp__Password…），不寫進程式庫。
    /// </summary>
    public static IServiceCollection AddDealFlow(this IServiceCollection services, IConfiguration cfg)
    {
        var dataRoot = Path.GetFullPath(cfg["DealFlow:DataRoot"] ?? "data");
        var outputRoot = Path.GetFullPath(cfg["DealFlow:OutputRoot"] ?? "output");
        DateOnly? today = DateOnly.TryParse(cfg["DealFlow:Today"], out var t) ? t : null;

        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cfg.GetConnectionString("Default")
            ?? throw new InvalidOperationException("請設定環境變數 ConnectionStrings__Default（PostgreSQL／Supabase 連線字串）")));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        var clock = new SystemClock(today);
        services.AddSingleton<IClock>(clock);
        services.AddSingleton<IConfigProvider>(new ConfigLoader(dataRoot));
        services.AddSingleton<IMaterialReader>(new MaterialReader(dataRoot, clock.Today.Year));
        services.AddSingleton<IExtractor>(new CachedExtractor(dataRoot));
        services.AddSingleton<IQuoteDocumentWriter>(new DocxQuoteWriter(
            Path.GetFullPath(cfg["DealFlow:QuoteTemplate"] ?? "templates/報價單範本.docx"), Path.Combine(outputRoot, "報價單")));

        var smtp = new SmtpOptions();
        cfg.GetSection("Smtp").Bind(smtp);
        if (string.IsNullOrEmpty(smtp.ArchiveDir)) smtp.ArchiveDir = Path.Combine(outputRoot, "已寄出信件");
        services.AddSingleton(smtp);
        services.AddSingleton<IMailSender, SmtpMailSender>();

        services.AddScoped<ImportService>();
        services.AddScoped<CaseService>();
        services.AddScoped<QuoteService>();
        services.AddScoped<MailService>();
        services.AddScoped<ReportService>();
        return services;
    }
}
