using TripFundPro.Domain.Entities;
using TripFundPro.Domain.Enums;

namespace TripFundPro.Application.Features.Receipts;

public sealed record ReceiptDto(
    Guid Id,
    ReceiptTarget Target,
    Guid TargetId,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset CreatedAt)
{
    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
    public bool IsPdf => ContentType == "application/pdf";
}

public sealed record UploadReceiptRequest(
    ReceiptTarget Target,
    Guid TargetId,
    string FileName,
    string ContentType,
    long Length,
    Stream Content,
    Guid? Id = null);

/// <summary>An opened receipt. The caller owns (and must dispose) <see cref="Content"/>.</summary>
public sealed record ReceiptFile(Stream Content, string ContentType, string FileName);

internal static class ReceiptMappings
{
    public static ReceiptDto ToDto(this ReceiptAttachment r) =>
        new(r.Id, r.Target, r.TargetId, r.FileName, r.ContentType, r.SizeBytes, r.CreatedAt);

    public static IReadOnlyList<ReceiptDto> ToDtos(this IEnumerable<ReceiptAttachment> receipts) =>
        receipts.Where(r => !r.IsDeleted).OrderBy(r => r.CreatedAt).Select(ToDto).ToList();
}
