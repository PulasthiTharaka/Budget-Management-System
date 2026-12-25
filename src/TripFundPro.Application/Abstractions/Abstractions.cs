using Microsoft.EntityFrameworkCore;
using TripFundPro.Domain.Entities;

namespace TripFundPro.Application.Abstractions;

/// <summary>
/// Unit of work over the application tables. Implemented by the EF Core <c>AppDbContext</c> in Infrastructure.
/// </summary>
/// <remarks>
/// Exposing <see cref="DbSet{TEntity}"/> keeps queries expressive (projection, Include, async LINQ) without a
/// repository-per-entity layer. The trade-off is an EF Core package reference in Application, which is accepted here.
/// </remarks>
public interface IAppDbContext : IAsyncDisposable
{
    DbSet<Event> Events { get; }
    DbSet<EventMember> EventMembers { get; }
    DbSet<Advance> Advances { get; }
    DbSet<ExpenseCategory> ExpenseCategories { get; }
    DbSet<Expense> Expenses { get; }
    DbSet<ExpenseSplit> ExpenseSplits { get; }
    DbSet<ExpenseItem> ExpenseItems { get; }
    DbSet<Settlement> Settlements { get; }
    DbSet<EventCategoryBudget> CategoryBudgets { get; }
    DbSet<PaymentDetail> PaymentDetails { get; }
    DbSet<EventShareLink> ShareLinks { get; }
    DbSet<ReceiptAttachment> Receipts { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// SQL Server <c>MIN_ACTIVE_ROWVERSION()</c>: every row with a lower rowversion is committed.
    /// Used as the exclusive upper bound of a sync page so in-flight transactions are never skipped.
    /// </summary>
    Task<ulong> GetMinActiveRowVersionAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Creates a short-lived <see cref="IAppDbContext"/> per operation. Application services always use this factory
/// (instead of a long-lived scoped context) so they behave identically in the stateless API and inside long-lived
/// Blazor Server circuits, where a shared DbContext would be hit concurrently.
/// </summary>
public interface IAppDbContextFactory
{
    Task<IAppDbContext> CreateAsync(CancellationToken cancellationToken = default);
}

/// <summary>The authenticated caller. Implemented per host (HTTP context for the API, circuit state for Blazor).</summary>
public interface ICurrentUser
{
    string? UserId { get; }
    string? Email { get; }
    string? Name { get; }
    bool IsAuthenticated { get; }
    bool IsAdmin { get; }
}

/// <summary>Blob storage abstraction for receipts (local disk or Azure Blob Storage).</summary>
public interface IFileStorage
{
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken = default);
    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}

/// <summary>Looks up registered users so an organizer can link a member to an account by email.</summary>
public interface IUserDirectory
{
    Task<string?> FindUserIdByEmailAsync(string email, CancellationToken cancellationToken = default);
}
