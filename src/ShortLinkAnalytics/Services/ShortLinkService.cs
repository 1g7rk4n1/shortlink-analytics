using Microsoft.Extensions.Caching.Memory;
using ShortLinkAnalytics.Models;

namespace ShortLinkAnalytics.Services;

public sealed record ServiceResult<T>(bool IsSuccess, T? Data, string? Error = null, int StatusCode = 200);

/// <summary>
/// Uygulamanın ana iş mantığı (Business Logic) katmanı:
/// Link kısaltma, önbellekli (Cache-Aside) yönlendirme ve tıklama analitiği hesaplama.
/// </summary>
public sealed class ShortLinkService
{
    private readonly IShortLinkRepository _repository;
    private readonly IMemoryCache _cache;
    private long _cacheHits;
    private long _cacheMisses;

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    public ShortLinkService(IShortLinkRepository repository, IMemoryCache cache)
    {
        _repository = repository;
        _cache = cache;
    }

    private static string CacheKey(string code) => $"shortlink:{code.ToLowerInvariant()}";

    public async Task<ServiceResult<ShortLinkResponse>> CreateAsync(CreateShortLinkRequest request, string baseUrl)
    {
        if (!ShortCodeGenerator.TryNormalizeUrl(request.OriginalUrl, out var normalizedUrl, out var urlError))
        {
            return new ServiceResult<ShortLinkResponse>(false, null, urlError, 400);
        }

        if (request.ExpiresInDays is <= 0 or > 3650)
        {
            return new ServiceResult<ShortLinkResponse>(false, null, "Geçerlilik süresi 1 ile 3650 gün arasında olmalıdır.", 400);
        }

        string shortCode;
        if (!string.IsNullOrWhiteSpace(request.CustomAlias))
        {
            var alias = ShortCodeGenerator.NormalizeAlias(request.CustomAlias);
            if (!ShortCodeGenerator.IsValidCustomAlias(alias))
            {
                return new ServiceResult<ShortLinkResponse>(false, null, "Özel kısa ad 3-24 karakter olmalı ve sadece harf, rakam, '-' veya '_' içermelidir.", 400);
            }

            if (await _repository.ExistsAsync(alias))
            {
                return new ServiceResult<ShortLinkResponse>(false, null, $"'{alias}' kısa adı zaten kullanılıyor.", 409);
            }

            shortCode = alias;
        }
        else
        {
            // Benzersiz (çakışmayan) rastgele Base62 kod üret
            shortCode = ShortCodeGenerator.Generate();
            while (await _repository.ExistsAsync(shortCode))
            {
                shortCode = ShortCodeGenerator.Generate();
            }
        }

        var now = DateTime.UtcNow;
        var entity = new ShortLink
        {
            ShortCode = shortCode,
            OriginalUrl = normalizedUrl,
            CreatedAtUtc = now,
            ExpiresAtUtc = request.ExpiresInDays.HasValue ? now.AddDays(request.ExpiresInDays.Value) : null
        };

        await _repository.AddAsync(entity);

        // Yeni oluşturulan linki hemen önbelleğe (RAM) al
        _cache.Set(CacheKey(shortCode), entity, CacheDuration);

        return new ServiceResult<ShortLinkResponse>(true, ToResponse(entity, baseUrl), StatusCode: 201);
    }

    public async Task<ServiceResult<string>> ResolveAndTrackAsync(string shortCode, string? userAgent, string? referer)
    {
        var key = CacheKey(shortCode);

        // 1. Önce RAM önbelleğine (Cache) bak — hızlı yol!
        if (_cache.TryGetValue(key, out ShortLink? link) && link is not null)
        {
            Interlocked.Increment(ref _cacheHits);
        }
        else
        {
            // 2. Önbellekte yoksa kalıcı depodan getir ve önbelleğe ekle
            Interlocked.Increment(ref _cacheMisses);
            link = await _repository.GetByCodeAsync(shortCode);
            if (link is null)
            {
                return new ServiceResult<string>(false, null, "Kısa link bulunamadı.", 404);
            }

            _cache.Set(key, link, CacheDuration);
        }

        // Süresi dolmuş mu kontrol et
        if (link.ExpiresAtUtc.HasValue && link.ExpiresAtUtc.Value <= DateTime.UtcNow)
        {
            return new ServiceResult<string>(false, null, "Bu kısa linkin süresi dolmuş.", 410);
        }

        // Tıklama analitiğini kaydet
        var (device, browser) = UserAgentParser.Parse(userAgent);
        var clickEvent = new ClickEvent
        {
            ClickedAtUtc = DateTime.UtcNow,
            DeviceType = device,
            Browser = browser,
            Referer = string.IsNullOrWhiteSpace(referer) ? "Direct" : referer
        };

        await _repository.AddClickAsync(link.ShortCode, clickEvent);

        return new ServiceResult<string>(true, link.OriginalUrl, StatusCode: 302);
    }

    public async Task<IReadOnlyList<ShortLinkResponse>> GetAllAsync(string baseUrl)
    {
        var links = await _repository.GetAllAsync();
        return links.Select(x => ToResponse(x, baseUrl)).ToList();
    }

    public async Task<ServiceResult<LinkAnalyticsResponse>> GetAnalyticsAsync(string shortCode, string baseUrl)
    {
        var link = await _repository.GetByCodeAsync(shortCode);
        if (link is null)
        {
            return new ServiceResult<LinkAnalyticsResponse>(false, null, "Kısa link bulunamadı.", 404);
        }

        var byDevice = link.Clicks
            .GroupBy(c => c.DeviceType)
            .ToDictionary(g => g.Key, g => g.Count());

        var byBrowser = link.Clicks
            .GroupBy(c => c.Browser)
            .ToDictionary(g => g.Key, g => g.Count());

        var byDate = link.Clicks
            .GroupBy(c => c.ClickedAtUtc.ToString("yyyy-MM-dd"))
            .OrderBy(g => g.Key)
            .ToDictionary(g => g.Key, g => g.Count());

        var recent = link.Clicks
            .OrderByDescending(c => c.ClickedAtUtc)
            .Take(20)
            .ToList();

        var analytics = new LinkAnalyticsResponse(
            link.ShortCode,
            $"{baseUrl.TrimEnd('/')}/r/{link.ShortCode}",
            link.OriginalUrl,
            link.CreatedAtUtc,
            link.ExpiresAtUtc,
            link.Clicks.Count,
            byDevice,
            byBrowser,
            byDate,
            recent
        );

        return new ServiceResult<LinkAnalyticsResponse>(true, analytics, StatusCode: 200);
    }

    public async Task<bool> DeleteAsync(string shortCode)
    {
        var deleted = await _repository.DeleteAsync(shortCode);
        if (deleted)
        {
            _cache.Remove(CacheKey(shortCode));
        }

        return deleted;
    }

    public async Task<SystemMetricsResponse> GetMetricsAsync()
    {
        var links = await _repository.GetAllAsync();
        var totalClicks = links.Sum(x => x.Clicks.Count);
        var hits = Interlocked.Read(ref _cacheHits);
        var misses = Interlocked.Read(ref _cacheMisses);
        var totalLookups = hits + misses;
        var hitRate = totalLookups == 0 ? 0.0 : Math.Round((double)hits / totalLookups * 100.0, 1);

        return new SystemMetricsResponse(
            links.Count,
            totalClicks,
            hits,
            misses,
            hitRate
        );
    }

    private static ShortLinkResponse ToResponse(ShortLink link, string baseUrl)
    {
        var isExpired = link.ExpiresAtUtc.HasValue && link.ExpiresAtUtc.Value <= DateTime.UtcNow;
        return new ShortLinkResponse(
            link.ShortCode,
            $"{baseUrl.TrimEnd('/')}/r/{link.ShortCode}",
            link.OriginalUrl,
            link.CreatedAtUtc,
            link.ExpiresAtUtc,
            link.Clicks.Count,
            isExpired
        );
    }
}
