using System.Text;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;

namespace TripFundPro.UnitTests;

public class FileSignatureTests
{
    private static byte[] IsoFile(string brand) => [0, 0, 0, 24, .. Encoding.ASCII.GetBytes("ftyp" + brand), 0, 0, 0, 0];

    [Theory]
    [InlineData("heic")]
    [InlineData("heix")]
    [InlineData("mif1")]
    public void Heic_photos_are_accepted(string brand) =>
        Assert.True(FileSignatures.Matches(IsoFile(brand), "image/heic"));

    [Theory]
    [InlineData("isom")]
    [InlineData("mp42")]
    [InlineData("qt  ")]
    public void Videos_declared_as_heic_are_rejected(string brand) =>
        Assert.False(FileSignatures.Matches(IsoFile(brand), "image/heic"));

    [Fact]
    public void Common_receipt_types_match_their_own_type_only()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["image/jpeg"] = [0xFF, 0xD8, 0xFF, 0xE0],
            ["image/png"] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            ["image/webp"] = Encoding.ASCII.GetBytes("RIFF0000WEBP"),
            ["application/pdf"] = Encoding.ASCII.GetBytes("%PDF-1.7"),
            ["image/heic"] = IsoFile("heic"),
        };

        foreach (var (type, content) in files)
        foreach (var declared in files.Keys)
            Assert.Equal(type == declared, FileSignatures.Matches(content, declared));
    }

    [Fact]
    public async Task Empty_large_and_renamed_files_are_rejected()
    {
        async Task<string> Error(byte[] content, long max) =>
            (await Assert.ThrowsAsync<DomainException>(() =>
                FileSignatures.BufferAndVerifyAsync(new MemoryStream(content), "image/png", max, CancellationToken.None))).Message;

        Assert.Equal("The file is empty.", await Error([], 100));
        Assert.Equal("The file is too large.", await Error(new byte[101], 100));
        Assert.Equal("The file content does not match its type.", await Error("MZ not a picture"u8.ToArray(), 100));
    }

    [Fact]
    public async Task A_verified_file_is_returned_from_the_start()
    {
        var pdf = "%PDF-1.7 sample"u8.ToArray();
        using var buffer = await FileSignatures.BufferAndVerifyAsync(new MemoryStream(pdf), "application/pdf", 100, CancellationToken.None);
        Assert.Equal(0, buffer.Position);
        Assert.Equal(pdf, buffer.ToArray());
    }
}
