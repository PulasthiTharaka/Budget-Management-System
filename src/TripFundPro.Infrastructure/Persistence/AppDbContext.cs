using System.Buffers.Binary;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Domain.Entities;
using TripFundPro.Infrastructure.Identity;

namespace TripFundPro.Infrastructure.Persistence;

/// <summary>Single SQL Server database holding both ASP.NET Identity tables and the TripFund tables.</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser>(options), IAppDbContext
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventMember> EventMembers => Set<EventMember>();
    public DbSet<Advance> Advances => Set<Advance>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ExpenseSplit> ExpenseSplits => Set<ExpenseSplit>();
    public DbSet<ExpenseItem> ExpenseItems => Set<ExpenseItem>();
    public DbSet<Settlement> Settlements => Set<Settlement>();
    public DbSet<EventCategoryBudget> CategoryBudgets => Set<EventCategoryBudget>();
    public DbSet<PaymentDetail> PaymentDetails => Set<PaymentDetail>();
    public DbSet<EventShareLink> ShareLinks => Set<EventShareLink>();
    public DbSet<ReceiptAttachment> Receipts => Set<ReceiptAttachment>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Money everywhere unless a configuration overrides it (percentages / units use 9,4).
        builder.Properties<decimal>().HavePrecision(18, 2);
        builder.Properties<decimal?>().HavePrecision(18, 2);
    }

    public async Task<ulong> GetMinActiveRowVersionAsync(CancellationToken cancellationToken = default)
    {
        var bytes = await Database
            .SqlQueryRaw<byte[]>("SELECT MIN_ACTIVE_ROWVERSION() AS [Value]")
            .SingleAsync(cancellationToken);
        return BinaryPrimitives.ReadUInt64BigEndian(bytes);
    }
}

/// <summary>Creates a fresh context per operation (see <see cref="IAppDbContextFactory"/>).</summary>
internal sealed class AppDbContextFactory(IDbContextFactory<AppDbContext> inner) : IAppDbContextFactory
{
    public async Task<IAppDbContext> CreateAsync(CancellationToken cancellationToken = default) =>
        await inner.CreateDbContextAsync(cancellationToken);
}
