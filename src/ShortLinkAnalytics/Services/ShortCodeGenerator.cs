using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ShortLinkAnalytics.Services;

/// <summary>
/// Güvenli Base62 kısa kod üretir ve URL / özel takma ad doğrulaması yapar.
/// </summary>
public static partial class ShortCodeGenerator
{
    private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    [GeneratedRegex("^[a-zA-Z0-9_-]{3,24}$")]
    private static partial Regex AliasRegex();

    public static string Generate(int length = 6)
    {
        Span<byte> bytes = stackalloc byte[length];
        RandomNumberGenerator.Fill(bytes);

        var chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = Alphabet[bytes[i] % Alphabet.Length];
        }

        return new string(chars);
    }

    public static bool TryNormalizeUrl(string? input, out string normalizedUrl, out string error)
    {
        normalizedUrl = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "URL boş olamaz.";
            return false;
        }

        var trimmed = input.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            error = "Geçerli bir URL girin (örn. https://www.teknofest.org).";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "Güvenlik nedeniyle yalnızca http:// ve https:// linkleri desteklenir.";
            return false;
        }

        normalizedUrl = uri.ToString();
        return true;
    }

    public static string NormalizeAlias(string alias)
    {
        var trimmed = alias.Trim()
            .Replace('ı', 'i').Replace('İ', 'I')
            .Replace('ş', 's').Replace('Ş', 'S')
            .Replace('ğ', 'g').Replace('Ğ', 'G')
            .Replace('ü', 'u').Replace('Ü', 'U')
            .Replace('ö', 'o').Replace('Ö', 'O')
            .Replace('ç', 'c').Replace('Ç', 'C')
            .Replace(' ', '-');

        return trimmed;
    }

    public static bool IsValidCustomAlias(string alias) => AliasRegex().IsMatch(alias);
}
