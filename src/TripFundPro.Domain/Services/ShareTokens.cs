using System.Security.Cryptography;
using System.Text;

namespace TripFundPro.Domain.Services;

/// <summary>Creates and hashes the secret tokens behind public share links.</summary>
public static class ShareTokens
{
    /// <summary>32 random bytes (256 bits), so tokens cannot be guessed.</summary>
    private const int TokenBytes = 32;

    /// <summary>Returns a new URL-safe token and the hash to store.</summary>
    public static (string Token, string Hash) Create()
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
        return (token, Hash(token));
    }

    /// <summary>Lower-case hex SHA-256 of the token, which is what the database stores.</summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Cheap shape check before touching the database: 43 URL-safe base64 characters.</summary>
    public static bool LooksValid(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
