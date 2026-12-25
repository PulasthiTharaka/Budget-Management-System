using FluentValidation;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Sharing;

public sealed record ShareLinkDto(
    Guid Id,
    string? Label,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastAccessedAt,
    int AccessCount,
    bool IsActive);

/// <param name="Token">The secret part of the link. Returned only once, when the link is created.</param>
public sealed record CreatedShareLinkDto(ShareLinkDto Link, string Token);

/// <param name="ExpiresInDays">1 to 365 days; null for a link that lasts until revoked.</param>
public sealed record CreateShareLinkRequest(string? Label = null, int? ExpiresInDays = 30);

// ── What an anonymous visitor sees. No emails, phone numbers, receipts or payment details. ─────────────────────────

public sealed record PublicMemberBalanceDto(string DisplayName, decimal Contributed, decimal Consumed, decimal Net);

public sealed record PublicTransferDto(string From, string To, decimal Amount);

public sealed record PublicExpenseDto(
    DateOnly Date,
    string Title,
    string Category,
    string CategoryIcon,
    string CategoryColor,
    string PaidBy,
    decimal Amount,
    string CurrencyCode,
    decimal OriginalAmount,
    SplitType SplitType,
    int ParticipantCount);

public sealed record PublicEventDto(
    string Title,
    string? Description,
    DateOnly StartDate,
    DateOnly? EndDate,
    EventStatus Status,
    string Currency,
    decimal TotalSpent,
    decimal TotalCollected,
    BudgetOverviewDto Budgets,
    IReadOnlyList<PublicMemberBalanceDto> Balances,
    IReadOnlyList<PublicTransferDto> SuggestedTransfers,
    IReadOnlyList<PublicExpenseDto> Expenses,
    DateTimeOffset GeneratedAt,
    DateTimeOffset? LinkExpiresAt);

public sealed class CreateShareLinkValidator : AbstractValidator<CreateShareLinkRequest>
{
    public CreateShareLinkValidator()
    {
        RuleFor(x => x.Label).MaximumLength(100);
        RuleFor(x => x.ExpiresInDays).InclusiveBetween(1, 365).When(x => x.ExpiresInDays is not null);
    }
}
