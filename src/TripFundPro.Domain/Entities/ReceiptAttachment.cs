using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Domain.Entities;

/// <summary>
/// A bill / receipt / bank slip (image or PDF). An expense, advance or settlement can have several.
/// The binary lives in <c>IFileStorage</c> (local disk or Azure Blob); only metadata is stored here.
/// Files are always served through an authorised endpoint, never through a public URL.
/// </summary>
public class ReceiptAttachment : BaseEntity
{
    public Guid EventId { get; set; }

    public ReceiptTarget Target { get; set; }
    public Guid? ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    public Guid? AdvanceId { get; set; }
    public Advance? Advance { get; set; }
    public Guid? SettlementId { get; set; }
    public Settlement? Settlement { get; set; }

    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }

    /// <summary>Provider-specific key, e.g. "{eventId}/{receiptId}.jpg".</summary>
    public required string StorageKey { get; set; }

    public Guid TargetId => Target switch
    {
        ReceiptTarget.Expense => ExpenseId!.Value,
        ReceiptTarget.Advance => AdvanceId!.Value,
        _ => SettlementId!.Value,
    };
}
