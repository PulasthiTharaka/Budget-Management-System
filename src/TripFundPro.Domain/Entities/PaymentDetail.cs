using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;
using TripFundPro.Domain.Services;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// Where a member wants to receive money: a bank account, IBAN, UPI id or wallet, optionally with a QR code image.
/// </summary>
/// <remarks>
/// Belongs to exactly one owner: a registered user (<see cref="UserId"/>, shown in every event the user is part of)
/// or a single event member without an account (<see cref="EventMemberId"/>, entered by an organizer).
/// Details are only shown to people who share an event with the owner.
/// </remarks>
public class PaymentDetail : BaseEntity
{
    /// <summary>Owner when the details belong to a registered user.</summary>
    public string? UserId { get; set; }

    /// <summary>Owner when the details belong to a member without an account.</summary>
    public Guid? EventMemberId { get; set; }
    public EventMember? EventMember { get; set; }

    public PaymentDetailType Type { get; set; } = PaymentDetailType.BankAccount;

    /// <summary>Short name shown on settle-up cards, for example "Sampath savings".</summary>
    public required string Label { get; set; }
    public string? AccountName { get; set; }

    /// <summary>Account number, IBAN, UPI id or wallet number, depending on <see cref="Type"/>.</summary>
    public required string AccountIdentifier { get; set; }
    public string? BankName { get; set; }

    /// <summary>Branch name or code, or a SWIFT/BIC code.</summary>
    public string? BranchOrSwift { get; set; }
    public string? Notes { get; set; }

    /// <summary>Storage key of an uploaded QR code image, if any.</summary>
    public string? QrStorageKey { get; set; }
    public string? QrContentType { get; set; }

    /// <summary>The owner's preferred way to be paid. At most one per owner.</summary>
    public bool IsPreferred { get; set; }

    /// <summary>
    /// Normalizes and checks <see cref="AccountIdentifier"/> for the chosen <see cref="Type"/>: IBANs are validated
    /// with the ISO 13616 mod-97 checksum and UPI ids must look like <c>name@bank</c>.
    /// </summary>
    public void SetAccount(PaymentDetailType type, string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) throw new DomainException("Enter the account number, IBAN or UPI id.");
        var value = identifier.Trim();

        switch (type)
        {
            case PaymentDetailType.Iban:
                value = PaymentIdentifiers.NormalizeIban(value);
                if (!PaymentIdentifiers.IsValidIban(value)) throw new DomainException("This IBAN is not valid. Check it for typos.");
                break;
            case PaymentDetailType.Upi:
                value = value.ToLowerInvariant();
                if (!PaymentIdentifiers.IsValidUpiId(value)) throw new DomainException("A UPI id looks like name@bank.");
                break;
        }

        Type = type;
        AccountIdentifier = value;
    }
}
