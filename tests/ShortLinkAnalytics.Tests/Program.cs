using Microsoft.Extensions.Caching.Memory;
using ShortLinkAnalytics.Models;
using ShortLinkAnalytics.Services;

int passed = 0;
int failed = 0;

async Task RunTest(string name, Func<Task> test)
{
    try
    {
        await test();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name} -> {ex.Message}");
        failed++;
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var tempDir = Path.Combine(Path.GetTempPath(), $"shortlink-tests-{Guid.NewGuid():N}");
Directory.CreateDirectory(tempDir);

try
{
    await RunTest("1. Geçerli URL kısaltma ve Base62 kod üretimi", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t1.json"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        var res = await svc.CreateAsync(new CreateShortLinkRequest("https://www.teknofest.org"), "http://localhost:5000");
        Assert(res.IsSuccess && res.StatusCode == 201, "201 dönmeliydi.");
        Assert(res.Data!.ShortCode.Length == 6, "Kod 6 karakter olmalı.");
        Assert(res.Data.ShortUrl == $"http://localhost:5000/r/{res.Data.ShortCode}", "Kısa URL formatı yanlış.");
    });

    await RunTest("2. Güvenli olmayan URL (javascript:) reddedilmeli", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t2.json"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        var res = await svc.CreateAsync(new CreateShortLinkRequest("javascript:alert(1)"), "http://localhost:5000");
        Assert(!res.IsSuccess && res.StatusCode == 400, "Güvensiz şema 400 ile reddedilmeliydi.");
    });

    await RunTest("3. Özel kısa ad (custom alias) ve çakışma kontrolü (409)", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t3.json"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        var first = await svc.CreateAsync(new CreateShortLinkRequest("https://github.com", "my-cv"), "http://localhost:5000");
        var duplicate = await svc.CreateAsync(new CreateShortLinkRequest("https://google.com", "my-cv"), "http://localhost:5000");

        Assert(first.IsSuccess && first.Data!.ShortCode == "my-cv", "Özel ad oluşturulmalıydı.");
        Assert(!duplicate.IsSuccess && duplicate.StatusCode == 409, "Aynı özel ad 409 Conflict dönmeliydi.");
    });

    await RunTest("4. Yönlendirme + Cihaz/Tarayıcı analitik takibi", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t4.json"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        var created = await svc.CreateAsync(new CreateShortLinkRequest("https://learn.microsoft.com", "dotnet"), "http://localhost:5000");
        var r1 = await svc.ResolveAndTrackAsync("dotnet", "Mozilla/5.0 (Windows NT 10.0) Chrome/125.0", "https://linkedin.com");
        var r2 = await svc.ResolveAndTrackAsync("dotnet", "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0) Mobile Safari/604.1", "");

        Assert(r1.IsSuccess && r1.StatusCode == 302, "302 yönlendirme dönmeliydi.");
        Assert(r2.IsSuccess, "İkinci tıklama başarılı olmalıydı.");

        var analytics = await svc.GetAnalyticsAsync("dotnet", "http://localhost:5000");
        Assert(analytics.IsSuccess && analytics.Data is not null && analytics.Data.TotalClicks == 2, "Toplam 2 tıklama olmalıydı.");
        Assert(analytics.Data!.ClicksByDevice["Desktop"] == 1 && analytics.Data.ClicksByDevice["Mobile"] == 1, "Cihaz dağılımı yanlış.");
        Assert(analytics.Data.ClicksByBrowser["Chrome"] == 1 && analytics.Data.ClicksByBrowser["Safari"] == 1, "Tarayıcı dağılımı yanlış.");
    });

    await RunTest("5. In-Memory Cache isabet/ıska (Hit/Miss) ölçümü", async () =>
    {
        var filePath = Path.Combine(tempDir, "t5.json");
        var repo1 = new JsonFileShortLinkRepository(filePath);
        using var cache1 = new MemoryCache(new MemoryCacheOptions());
        var svc1 = new ShortLinkService(repo1, cache1);
        await svc1.CreateAsync(new CreateShortLinkRequest("https://example.com", "cached1"), "http://localhost:5000");

        // Yeni servis başlat (boş cache -> ilk okuma diskten Miss, ikinci okuma RAM'den Hit!)
        var repo2 = new JsonFileShortLinkRepository(filePath);
        using var cache2 = new MemoryCache(new MemoryCacheOptions());
        var svc2 = new ShortLinkService(repo2, cache2);

        await svc2.ResolveAndTrackAsync("cached1", "Chrome/120.0", "");
        await svc2.ResolveAndTrackAsync("cached1", "Chrome/120.0", "");

        var metrics = await svc2.GetMetricsAsync();
        Assert(metrics.CacheMisses == 1 && metrics.CacheHits == 1, $"Beklenen 1 miss / 1 hit, gelen: {metrics.CacheMisses}/{metrics.CacheHits}");
        Assert(Math.Abs(metrics.CacheHitRatePercent - 50.0) < 0.01, "İsabet oranı %50 olmalıydı.");
    });

    await RunTest("6. Süresi dolmuş link 410 Gone dönmeli", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t6.json"));
        await repo.AddAsync(new ShortLink
        {
            ShortCode = "old123",
            OriginalUrl = "https://example.com",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-10),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1)
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        var res = await svc.ResolveAndTrackAsync("old123", "Chrome/120.0", "");
        Assert(!res.IsSuccess && res.StatusCode == 410, "Süresi dolmuş link 410 dönmeliydi.");
    });

    await RunTest("7. Silme işlemi hem depodan hem önbellekten (cache) temizlemeli", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t7.json"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        await svc.CreateAsync(new CreateShortLinkRequest("https://example.com", "delme"), "http://localhost:5000");
        var deleted = await svc.DeleteAsync("delme");
        var afterDelete = await svc.ResolveAndTrackAsync("delme", "Chrome/120.0", "");

        Assert(deleted, "Silme true dönmeliydi.");
        Assert(!afterDelete.IsSuccess && afterDelete.StatusCode == 404, "Silinen link 404 dönmeliydi.");
    });

    await RunTest("8. User-Agent ayrıştırıcı (Bot, Edge, Firefox, cURL)", async () =>
    {
        var (d1, b1) = UserAgentParser.Parse("Mozilla/5.0 Googlebot/2.1");
        var (d2, b2) = UserAgentParser.Parse("Mozilla/5.0 Chrome/120.0 Edg/120.0");
        var (d3, b3) = UserAgentParser.Parse("curl/8.4.0");

        Assert(d1 == "Bot", "Bot algılanmalıydı.");
        Assert(d2 == "Desktop" && b2 == "Edge", "Edge algılanmalıydı.");
        Assert(b3 == "cURL", "cURL algılanmalıydı.");
        await Task.CompletedTask;
    });

    await RunTest("9. Türkçe karakterli özel kısa ad otomatik normalize edilmeli", async () =>
    {
        var repo = new JsonFileShortLinkRepository(Path.Combine(tempDir, "t9.json"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new ShortLinkService(repo, cache);

        var res = await svc.CreateAsync(new CreateShortLinkRequest("https://github.com/1g7rk4n1", "gıthub"), "http://localhost:5000");
        Assert(res.IsSuccess && res.Data!.ShortCode == "github", $"Beklenen 'github', gelen '{res.Data?.ShortCode}'");
    });
}
finally
{
    if (Directory.Exists(tempDir))
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

Console.WriteLine($"\nTest Özeti: {passed} geçti, {failed} başarısız.");
Environment.Exit(failed == 0 ? 0 : 1);
