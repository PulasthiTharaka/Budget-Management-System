using System.Text;

namespace TripFundPro.Application.Common;

/// <summary>
/// Checks uploaded files by their first bytes ("magic numbers"), so a renamed executable cannot be stored as an image
/// just by declaring an image content type.
/// </summary>
internal static class FileSignatures
{
    /// <summary>Bytes needed by <see cref="Matches"/>.</summary>
    public const int HeaderLength = 16;

    /// <summary>
    /// Major brands used by HEIC and HEIF photos. MP4 and MOV videos are also "ftyp" files, so the brand is what tells
    /// them apart.
    /// </summary>
    private static readonly string[] HeicBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];

    public static bool Matches(ReadOnlySpan<byte> head, string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
        "image/png" => head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "application/pdf" => head.StartsWith("%PDF-"u8),
        "image/webp" => head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8),
        "image/heic" => head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8)
            && HeicBrands.Contains(Encoding.ASCII.GetString(head[8..12])),
        _ => false,
    };

    /// <summary>
    /// Copies an upload into memory (bounded by <paramref name="maxBytes"/>) and verifies its signature. Buffering lets
    /// non-seekable streams, such as Blazor's InputFile, be inspected before they reach storage.
    /// </summary>
    public static async Task<MemoryStream> BufferAndVerifyAsync(Stream content, string contentType, long maxBytes, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        try
        {
            await content.CopyToAsync(buffer, ct);
            if (buffer.Length == 0) throw new Domain.Common.DomainException("The file is empty.");
            if (buffer.Length > maxBytes) throw new Domain.Common.DomainException("The file is too large.");
            if (!Matches(buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, HeaderLength)), contentType))
                throw new Domain.Common.DomainException("The file content does not match its type.");
            buffer.Position = 0;
            return buffer;
        }
        catch
        {
            await buffer.DisposeAsync();
            throw;
        }
    }
}
