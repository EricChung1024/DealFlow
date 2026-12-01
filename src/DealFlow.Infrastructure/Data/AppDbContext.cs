using DealFlow.Application.Abstractions;
using DealFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace DealFlow.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<TrialCompany> TrialCompanies => Set<TrialCompany>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Case> Cases => Set<Case>();
    public DbSet<CaseField> CaseFields => Set<CaseField>();
    public DbSet<CaseConflict> CaseConflicts => Set<CaseConflict>();
    public DbSet<CaseFlag> CaseFlags => Set<CaseFlag>();
    public DbSet<StageHistory> StageHistories => Set<StageHistory>();
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<FollowUp> FollowUps => Set<FollowUp>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<Approval> Approvals => Set<Approval>();
    public DbSet<OutboxMail> Outbox => Set<OutboxMail>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<TrialCompany>().HasKey(x => x.Code);
        b.Entity<AppUser>().HasIndex(x => x.Email).IsUnique();
        b.Entity<Case>().HasIndex(x => x.CaseNo).IsUnique();
        b.Entity<Case>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerStaffId);
        b.Entity<Case>().HasMany(x => x.Fields).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Case>().HasMany(x => x.Conflicts).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Case>().HasMany(x => x.Flags).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Case>().HasMany(x => x.History).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Case>().HasMany(x => x.FollowUps).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Case>().HasMany(x => x.Quotes).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Case>().HasMany(x => x.Sources).WithOne().HasForeignKey(x => x.CaseId);
        b.Entity<Quote>().HasMany(x => x.Approvals).WithOne().HasForeignKey(x => x.QuoteId);
        b.Entity<Quote>().HasIndex(x => x.QuoteNo).IsUnique();
        b.Entity<Quote>().Property(x => x.Margin).HasPrecision(8, 4);
    }
}
