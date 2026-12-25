namespace TripFundPro.Application.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>A generated file (PDF / Excel) returned by report services.</summary>
public sealed record FileContent(byte[] Content, string ContentType, string FileName);

/// <summary>A stored file opened for streaming (QR codes and other user uploads).</summary>
public sealed record FileStreamContent(Stream Content, string ContentType, string FileName);
