namespace ShortLinkAnalytics.Models;

/// <summary>
/// Kısa bir linkin tüm bilgilerini tutan ana veri modeli.
/// </summary>
public sealed class ShortLink
{
    public string ShortCode { get; set; } = string.Empty;
    public string OriginalUrl { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAtUtc { get; set; }
    public List<ClickEvent> Clicks { get; set; } = [];
}

/// <summary>
/// Kısa linke yapılan her tekil tıklamanın analitik kaydı.
/// </summary>
public sealed class ClickEvent
{
    public DateTime ClickedAtUtc { get; set; } = DateTime.UtcNow;
    public string DeviceType { get; set; } = "Desktop";
    public string Browser { get; set; } = "Other";
    public string Referer { get; set; } = "Direct";
}

/// <summary>
/// Yeni kısa link oluştururken istemciden (kullanıcıdan) gelen istek gövdesi.
/// </summary>
public sealed record CreateShortLinkRequest(
    string OriginalUrl,
    string? CustomAlias = null,
    int? ExpiresInDays = null
);

/// <summary>
/// Link oluşturulduğunda veya listelendiğinde kullanıcıya dönülen özet bilgi.
/// </summary>
public sealed record ShortLinkResponse(
    string ShortCode,
    string ShortUrl,
    string OriginalUrl,
    DateTime CreatedAtUtc,
    DateTime? ExpiresAtUtc,
    int TotalClicks,
    bool IsExpired
);

/// <summary>
/// Tek bir kısa linkin detaylı tıklama istatistikleri.
/// </summary>
public sealed record LinkAnalyticsResponse(
    string ShortCode,
    string ShortUrl,
    string OriginalUrl,
    DateTime CreatedAtUtc,
    DateTime? ExpiresAtUtc,
    int TotalClicks,
    Dictionary<string, int> ClicksByDevice,
    Dictionary<string, int> ClicksByBrowser,
    Dictionary<string, int> ClicksByDate,
    List<ClickEvent> RecentClicks
);

/// <summary>
/// Sistemin genel sağlık ve önbellek (cache) performans metrikleri.
/// </summary>
public sealed record SystemMetricsResponse(
    int TotalLinks,
    int TotalClicks,
    long CacheHits,
    long CacheMisses,
    double CacheHitRatePercent
);
