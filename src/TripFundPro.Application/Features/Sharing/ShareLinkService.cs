using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Services;

namespace TripFundPro.Application.Features.Sharing;

public interface IShareLinkService
{
    Task<IReadOnlyList<ShareLinkDto>> ListAsync(Guid eventId, CancellationToken ct = default);

    /// <summary>Organizer: creates a read-only public link. The token is returned once and never stored in clear.</summary>
    Task<CreatedShareLinkDto> CreateAsync(Guid eventId, CreateShareLinkRequest request, CancellationToken ct = default);

    Task<ShareLinkDto> RevokeAsync(Guid eventId, Guid linkId, CancellationToken ct = default);
}

public interface IPublicEventService
{
    /// <summary>
    /// Anonymous, read-only view of an event through a share-link token. Unknown, expired and revoked tokens all give
    /// the same 404, so tokens cannot be probed.
    /// </summary>
    Task<PublicEventDto> GetAsync(string token, CancellationToken ct = default);
}

internal sealed class ShareLinkService(
    IAppDbContextFactory dbFactory,
    EventAccess access,
    TimeProvider clock,
    IValidator<CreateShareLinkRequest> validator) : IShareLinkService
{
    /// <summary>Caps how many live links an event can have, so a leaked organizer account cannot mint thousands.</summary>
    public const int MaxActiveLinks = 20;

    public async Task<IReadOnlyList<ShareLinkDto>> ListAsync(Guid eventId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireOrganizerAsync(db, eventId, ct);
        var now = clock.GetUtcNow();
        var links = await db.ShareLinks.AsNoTracking().Where(l => l.EventId == eventId)
            .OrderByDescending(l => l.CreatedAt).ToListAsync(ct);
        return links.Select(l => l.ToDto(now)).ToList();
    }

    public async Task<CreatedShareLinkDto> CreateAsync(Guid eventId, CreateShareLinkRequest request, CancellationToken ct = default)
    {
        await validator.ValidateAndThrowAsync(request, ct);
        await using var db = await dbFactory.CreateAsync(ct);
        var ctx = await access.RequireOrganizerAsync(db, eventId, ct);
        var now = clock.GetUtcNow();

        var active = await db.ShareLinks.CountAsync(l => l.EventId == eventId && l.RevokedAt == null &&
                                                         (l.ExpiresAt == null || l.ExpiresAt > now), ct);
        if (active >= MaxActiveLinks)
            throw new DomainException($"An event can have at most {MaxActiveLinks} active share links. Revoke one first.");

        var (token, hash) = ShareTokens.Create();
        var link = new EventShareLink
        {
            EventId = ctx.Event.Id,
            TokenHash = hash,
            Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
            ExpiresAt = request.ExpiresInDays is { } days ? now.AddDays(days) : null,
        };
        db.ShareLinks.Add(link);
        await db.SaveChangesAsync(ct);
        return new CreatedShareLinkDto(link.ToDto(now), token);
    }

    public async Task<ShareLinkDto> RevokeAsync(Guid eventId, Guid linkId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        await access.RequireOrganizerAsync(db, eventId, ct);
        var link = await db.ShareLinks.FirstOrDefaultAsync(l => l.Id == linkId && l.EventId == eventId, ct)
                   ?? throw new NotFoundException("Share link", linkId);
        var now = clock.GetUtcNow();
        link.Revoke(now);
        await db.SaveChangesAsync(ct);
        return link.ToDto(now);
    }
}

internal sealed class PublicEventService(IAppDbContextFactory dbFactory, TimeProvider clock) : IPublicEventService
{
    /// <summary>Access stats are written at most once a minute per link, so a busy link does not write on every view.</summary>
    private static readonly TimeSpan AccessWriteInterval = TimeSpan.FromMinutes(1);

    public async Task<PublicEventDto> GetAsync(string token, CancellationToken ct = default)
    {
        if (!ShareTokens.LooksValid(token)) throw NotFound();
        var hash = ShareTokens.Hash(token);
        var now = clock.GetUtcNow();

        await using var db = await dbFactory.CreateAsync(ct);
        var link = await db.ShareLinks.Include(l => l.Event).FirstOrDefaultAsync(l => l.TokenHash == hash, ct);
        // Event is null when it was soft-deleted (query filter).
        if (link is null || link.Event is null || !link.IsActive(now)) throw NotFound();

        if (link.LastAccessedAt is null || now - link.LastAccessedAt >= AccessWriteInterval)
        {
            link.RecordAccess(now);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { /* another visitor updated the counter; the view still works */ }
        }

        var evt = link.Event;
        var ledger = await EventLedger.LoadAsync(db, evt, ct);

        return new PublicEventDto(
            evt.Title,
            evt.Description,
            evt.StartDate,
            evt.EndDate,
            evt.Status,
            evt.Currency,
            ledger.TotalSpent,
            ledger.TotalCollected,
            await BudgetService.BuildOverviewAsync(db, ledger, ct),
            ledger.Balances.Select(b => new PublicMemberBalanceDto(b.DisplayName, b.NetContribution, b.ExpenseShare, b.Net)).ToList(),
            ledger.SuggestedTransfers.Select(t => new PublicTransferDto(ledger.NameOf(t.FromMemberId), ledger.NameOf(t.ToMemberId), t.Amount)).ToList(),
            ledger.Expenses
                .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.CreatedAt)
                .Select(e => new PublicExpenseDto(
                    e.ExpenseDate, e.Title, e.Category?.Name ?? "", e.Category?.Icon ?? "tag", e.Category?.Color ?? "#6c757d",
                    ledger.NameOf(e.PayerMemberId), e.TotalAmount, e.CurrencyCode, e.OriginalAmount, e.SplitType, e.Splits.Count))
                .ToList(),
            now,
            link.ExpiresAt);
    }

    private static NotFoundException NotFound() => new("Shared event", "link");
}

internal static class ShareLinkMappings
{
    public static ShareLinkDto ToDto(this EventShareLink l, DateTimeOffset now) => new(
        l.Id, l.Label, l.CreatedAt, l.ExpiresAt, l.RevokedAt, l.LastAccessedAt, l.AccessCount, l.IsActive(now));
}
