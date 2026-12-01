using System.Text;
using System.Text.Json.Serialization;
using DealFlow.Application.Pricing;
using DealFlow.Application.Rules;
using DealFlow.Application.Services;
using DealFlow.Infrastructure;
using DealFlow.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.IdentityModel.Tokens;

// 這個系統的時間都是台灣時間的「日期」，不用 UTC 轉換
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDealFlow(builder.Configuration);
builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    o.JsonSerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
});

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrEmpty(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("請設定環境變數 Jwt__Key（至少 32 字元）");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Issuer"],
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        RoleClaimType = System.Security.Claims.ClaimTypes.Role,
    };
});
builder.Services.AddAuthorization();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins((builder.Configuration["Cors:Origins"] ?? "http://localhost:5173").Split(','))
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

// 業務規則擋下來的操作回 400 並帶中文說明，給畫面直接顯示
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, msg) = ex switch
    {
        BusinessException or StageException or FormulaException => (400, ex.Message),
        _ => (500, "系統錯誤：" + ex?.Message),
    };
    ctx.Response.StatusCode = status;
    await ctx.Response.WriteAsJsonAsync(new { message = msg });
}));

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    // Supabase 的 postgres 資料庫本來就有 auth、storage 等內建資料表，
    // EnsureCreated() 會以為「已經建好」而跳過，所以改成自己檢查 Users 表在不在。
    var usersTableExists = db.Database
        .SqlQueryRaw<bool>("SELECT to_regclass('\"Users\"') IS NOT NULL AS \"Value\"")
        .AsEnumerable().First();
    if (!usersTableExists)
        db.GetService<IRelationalDatabaseCreator>().CreateTables();
    // 第一次啟動自動匯入展示資料
    if (!db.Users.Any())
        await scope.ServiceProvider.GetRequiredService<ImportService>()
            .ResetAndImportAsync(app.Configuration["DealFlow:DemoPassword"] ?? "demo1234");
}

app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();   // 前端 build 後放在 wwwroot，同一個網址就能展示
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/healthz", () => "ok");
app.MapFallbackToFile("index.html");
app.Run();
