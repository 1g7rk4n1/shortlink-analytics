using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using ShortLinkAnalytics.Models;
using ShortLinkAnalytics.Services;

var builder = WebApplication.CreateBuilder(args);

// Render vb. bulut ortamlarının verdiği dinamik PORT değişkenini dinle
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// Bulut ters vekil (Reverse Proxy) arkasında gerçek HTTPS şemasını ve ziyaretçi IP'sini al
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// 1. Bağımlılık Enjeksiyonu (Dependency Injection) kayıtları
var dataPath = Path.Combine(builder.Environment.ContentRootPath, "data", "links.json");
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<IShortLinkRepository>(_ => new JsonFileShortLinkRepository(dataPath));
builder.Services.AddSingleton<ShortLinkService>();

// 2. Hız Sınırlama (Rate Limiting) — spam/bot koruması: IP başına dakikada en fazla 20 link oluşturma
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            error = "Çok fazla istek gönderdiniz. Lütfen 1 dakika sonra tekrar deneyin.",
            statusCode = 429
        }, token);
    };

    options.AddPolicy("shorten-policy", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});

var app = builder.Build();

// Ters vekil başlıklarını, statik web arayüzünü ve Rate Limiter'ı aktif et
app.UseForwardedHeaders();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

static string GetBaseUrl(HttpRequest req) => $"{req.Scheme}://{req.Host}";

// Sağlık kontrolü
app.MapGet("/api/health", () => Results.Ok(new
{
    status = "healthy",
    service = "ShortLinkAnalytics",
    version = "1.0.0",
    timestampUtc = DateTime.UtcNow
}));

// Sistem metrikleri (Toplam link, tık, Cache isabet oranı)
app.MapGet("/api/metrics", async (ShortLinkService service) =>
    Results.Ok(await service.GetMetricsAsync()));

// Yeni kısa link oluştur (Rate Limit korumalı!)
app.MapPost("/api/links", async (CreateShortLinkRequest request, HttpRequest httpRequest, ShortLinkService service) =>
{
    var result = await service.CreateAsync(request, GetBaseUrl(httpRequest));
    if (!result.IsSuccess)
    {
        return Results.Json(new { error = result.Error }, statusCode: result.StatusCode);
    }

    return Results.Created($"/api/links/{result.Data!.ShortCode}/analytics", result.Data);
}).RequireRateLimiting("shorten-policy");

// Tüm kısa linkleri listele
app.MapGet("/api/links", async (HttpRequest httpRequest, ShortLinkService service) =>
    Results.Ok(await service.GetAllAsync(GetBaseUrl(httpRequest))));

// Tek bir kısa linkin tıklama analitiğini getir
app.MapGet("/api/links/{code}/analytics", async (string code, HttpRequest httpRequest, ShortLinkService service) =>
{
    var result = await service.GetAnalyticsAsync(code, GetBaseUrl(httpRequest));
    if (!result.IsSuccess)
    {
        return Results.Json(new { error = result.Error }, statusCode: result.StatusCode);
    }

    return Results.Ok(result.Data);
});

// Kısa linki sil
app.MapDelete("/api/links/{code}", async (string code, ShortLinkService service) =>
{
    var deleted = await service.DeleteAsync(code);
    return deleted
        ? Results.NoContent()
        : Results.Json(new { error = "Kısa link bulunamadı." }, statusCode: 404);
});

// Kısa linke tıklanınca asıl siteye yönlendir + tıklamayı kaydet
app.MapGet("/r/{code}", async (string code, HttpRequest httpRequest, ShortLinkService service) =>
{
    var userAgent = httpRequest.Headers.UserAgent.ToString();
    var referer = httpRequest.Headers.Referer.ToString();
    var result = await service.ResolveAndTrackAsync(code, userAgent, referer);

    if (!result.IsSuccess)
    {
        return Results.Json(new { error = result.Error }, statusCode: result.StatusCode);
    }

    return Results.Redirect(result.Data!, permanent: false);
});

app.Run();
