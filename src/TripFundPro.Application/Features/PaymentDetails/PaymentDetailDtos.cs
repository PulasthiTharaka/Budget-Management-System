using FluentValidation;
using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.PaymentDetails;

/// <param name="EventMemberId">Set when the details belong to a member without an account (entered by an organizer).</param>
public sealed record PaymentDetailDto(
    Guid Id,
    PaymentDetailType Type,
    string Label,
    string? AccountName,
    string AccountIdentifier,
    string? BankName,
    string? BranchOrSwift,
    string? Notes,
    bool HasQrCode,
    bool IsPreferred,
    Guid? EventMemberId,
    ulong RowVersion);

/// <summary>How one event member can be paid.</summary>
public sealed record MemberPaymentDetailsDto(Guid MemberId, string DisplayName, bool HasAccount, IReadOnlyList<PaymentDetailDto> Details);

/// <param name="Id">Optional client-generated id for a new entry (idempotent create).</param>
/// <param name="RowVersion">For updates: the version the client edited.</param>
public sealed record SavePaymentDetailRequest(
    PaymentDetailType Type,
    string Label,
    string AccountIdentifier,
    string? AccountName = null,
    string? BankName = null,
    string? BranchOrSwift = null,
    string? Notes = null,
    bool IsPreferred = false,
    Guid? Id = null,
    ulong? RowVersion = null);

/// <summary>A QR code image (PNG, JPEG or WEBP, at most 2 MB) for a payment detail.</summary>
public sealed record UploadQrCodeRequest(string ContentType, long Length, Stream Content);

public sealed class SavePaymentDetailValidator : AbstractValidator<SavePaymentDetailRequest>
{
    public SavePaymentDetailValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Label).NotEmpty().MaximumLength(60);
        RuleFor(x => x.AccountIdentifier).NotEmpty().MaximumLength(100);
        RuleFor(x => x.AccountName).MaximumLength(100);
        RuleFor(x => x.BankName).MaximumLength(100);
        RuleFor(x => x.BranchOrSwift).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(300);
    }
}

internal static class PaymentDetailMappings
{
    public static PaymentDetailDto ToDto(this PaymentDetail p) => new(
        p.Id, p.Type, p.Label, p.AccountName, p.AccountIdentifier, p.BankName, p.BranchOrSwift, p.Notes,
        p.QrStorageKey is not null, p.IsPreferred, p.EventMemberId, p.RowVersion);
}
