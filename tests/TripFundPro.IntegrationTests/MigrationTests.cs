using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TripFundPro.Infrastructure.Identity;
using TripFundPro.Infrastructure.Persistence;
using TripFundPro.IntegrationTests.Infrastructure;

namespace TripFundPro.IntegrationTests;

/// <summary>
/// Upgrades a database that holds v1 data (IsSettled flags, single-currency expenses) and checks the v2 backfill:
/// settled payments become Confirmed, open ones Pending, and expenses get the event currency at rate 1.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class MigrationTests(ApiFixture api)
{
    private const string V1 = "20261025073109_InitialCreate";
    private static readonly Guid Food = Guid.Parse("0190a000-0000-7000-8000-000000000003"); // seeded category

    [IntegrationFact]
    public async Task V1_data_is_backfilled_when_upgrading_to_v2()
    {
        var cs = api.Sql.NewDatabase("migrate");
        // Identity reads its schema version from the application services, so mirror the hosts or the model won't match.
        await using var appServices = new ServiceCollection()
            .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentityConfiguration.SchemaVersion)
            .BuildServiceProvider();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(cs)
            .UseApplicationServiceProvider(appServices)
            .Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(V1);

        Guid evt = Guid.NewGuid(), kasun = Guid.NewGuid(), nimal = Guid.NewGuid(), expense = Guid.NewGuid();
        Guid settled = Guid.NewGuid(), open = Guid.NewGuid();
        await ExecuteAsync(cs, $"""
            INSERT INTO Events (Id, Title, StartDate, Status, Budget, Currency, CreatedAt, CreatedBy, IsDeleted)
            VALUES ('{evt}', N'Old trip', '2026-10-01', N'Active', 50000, 'USD', '2026-10-01T08:00:00+00:00', N'user-k', 0);
            INSERT INTO EventMembers (Id, EventId, DisplayName, Role, IsActive, CreatedAt, IsDeleted)
            VALUES ('{kasun}', '{evt}', N'Kasun', N'Organizer', 1, '2026-10-01T08:00:00+00:00', 0),
                   ('{nimal}', '{evt}', N'Nimal', N'Participant', 1, '2026-10-01T08:00:00+00:00', 0);
            INSERT INTO Expenses (Id, EventId, PayerMemberId, CategoryId, Title, TotalAmount, ExpenseDate, SplitType, CreatedAt, IsDeleted)
            VALUES ('{expense}', '{evt}', '{kasun}', '{Food}', N'Dinner', 100.01, '2026-10-02', N'Equal', '2026-10-02T19:00:00+00:00', 0);
            INSERT INTO ExpenseSplits (Id, ExpenseId, MemberId, ShareAmount)
            VALUES (NEWID(), '{expense}', '{kasun}', 50.01), (NEWID(), '{expense}', '{nimal}', 50.00);
            INSERT INTO Settlements (Id, EventId, FromMemberId, ToMemberId, Amount, IsSettled, SettledDate, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted)
            VALUES ('{settled}', '{evt}', '{nimal}', '{kasun}', 30, 1, '2026-10-03', '2026-10-03T09:00:00+00:00', N'user-n', '2026-10-04T10:00:00+00:00', N'user-k', 0),
                   ('{open}', '{evt}', '{nimal}', '{kasun}', 20, 0, NULL, '2026-10-03T09:00:00+00:00', N'user-n', NULL, NULL, 0);
            """);

        await migrator.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var payments = await db.Settlements.IgnoreQueryFilters().AsNoTracking().Where(s => s.EventId == evt).ToDictionaryAsync(s => s.Id);
        Assert.Equal(Domain.Enums.SettlementStatus.Confirmed, payments[settled].Status);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 10, 0, 0, TimeSpan.Zero), payments[settled].ConfirmedAt);
        Assert.Equal("user-k", payments[settled].ConfirmedBy);
        Assert.Equal(Domain.Enums.SettlementStatus.Pending, payments[open].Status);
        Assert.Null(payments[open].ConfirmedAt);

        var upgraded = await db.Expenses.IgnoreQueryFilters().AsNoTracking().Include(e => e.Splits).SingleAsync(e => e.Id == expense);
        Assert.Equal("USD", upgraded.CurrencyCode);
        Assert.Equal(100.01m, upgraded.OriginalAmount);
        Assert.Equal(1m, upgraded.ExchangeRate);
        Assert.All(upgraded.Splits, s => Assert.Equal(s.ShareAmount, s.OriginalShareAmount));

        // And back down: the v1 flag is rebuilt from the status.
        await migrator.MigrateAsync(V1);
        Assert.Equal(1, await ScalarAsync(cs, $"SELECT CAST(IsSettled AS int) FROM Settlements WHERE Id = '{settled}'"));
        Assert.Equal(0, await ScalarAsync(cs, $"SELECT CAST(IsSettled AS int) FROM Settlements WHERE Id = '{open}'"));
    }

    private static async Task ExecuteAsync(string cs, string sql)
    {
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<int> ScalarAsync(string cs, string sql)
    {
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }
}
