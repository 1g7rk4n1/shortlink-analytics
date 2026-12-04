namespace ShortLinkAnalytics.Services;

/// <summary>
/// Tarayıcıdan gelen User-Agent başlığından cihaz tipi ve tarayıcı bilgisini çıkarır.
/// </summary>
public static class UserAgentParser
{
    public static (string DeviceType, string Browser) Parse(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return ("Desktop", "Other");
        }

        var ua = userAgent.ToLowerInvariant();

        string device =
            ua.Contains("bot") || ua.Contains("crawler") || ua.Contains("spider") ? "Bot" :
            ua.Contains("mobile") || ua.Contains("android") || ua.Contains("iphone") || ua.Contains("ipad") ? "Mobile" :
            "Desktop";

        string browser =
            ua.Contains("edg/") ? "Edge" :
            ua.Contains("opr/") || ua.Contains("opera") ? "Opera" :
            ua.Contains("chrome/") && !ua.Contains("edg/") ? "Chrome" :
            ua.Contains("firefox/") ? "Firefox" :
            ua.Contains("safari/") && !ua.Contains("chrome/") ? "Safari" :
            ua.Contains("curl") ? "cURL" :
            "Other";

        return (device, browser);
    }
}
