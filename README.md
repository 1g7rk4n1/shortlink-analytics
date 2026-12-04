# ShortLink Analytics — URL Kısaltıcı, Tıklama Analitiği ve Rate Limiter Servisi

**ASP.NET Core 10 (C#)** ile geliştirilmiş, **Cache-Aside (In-Memory Cache)** mimarisine, **IP bazlı Rate Limiting** korumasına, **Repository Pattern** ile soyutlanmış kalıcı depolamaya ve canlı bir web yönetim paneline sahip REST API servisidir.

## Temel Özellikler

- **Güvenli Kısa Kod Üretimi:** `RandomNumberGenerator` kullanarak kriptografik olarak güvenli 6 karakterli **Base62** kısa kodlar üretir; `javascript:` / `data:` gibi zararlı URL şemalarını engeller.
- **Özel Takma Ad (Custom Alias) & Süre Sınırı:** İsteğe bağlı özel kısa ad (`/r/cv-2026`) ve gün bazlı geçerlilik süresi (`410 Gone` desteği).
- **Tıklama Analitiği:** Her yönlendirmede (`302 Found`) tıklama zamanı, cihaz tipi (`Mobile`, `Desktop`, `Bot`), tarayıcı (`Chrome`, `Safari`, `Edge`, `Firefox`) ve kaynak (`Referer`) bilgilerini kaydeder.
- **In-Memory Cache (Cache-Aside Pattern):** Sık erişilen kısa linkleri RAM'de tutarak disk okumasını azaltır; `/api/metrics` üzerinden **Cache Hit Rate (%)** canlı izlenebilir.
- **Rate Limiting (Spam/Bot Koruması):** ASP.NET Core yerleşik `FixedWindowLimiter` ile IP başına dakikada en fazla **20** link oluşturma isteğine izin verir; aşım durumunda `429 Too Many Requests` döner.
- **Canlı Web Paneli & API Günlüğü:** Link oluşturma, kopyalama, analitik grafiklerini inceleme ve arka planda çalışan HTTP isteklerini gerçek zamanlı gözlemleme.
- **Docker & Otomatik Testler:** Multi-stage `Dockerfile` ve uçtan uca 8 senaryoyu doğrulayan otomatik test paketi.

## Mimari Akış

```mermaid
flowchart LR
    Client["Tarayıcı / İstemci"] --> RL["Rate Limiter (20 istek/dk)"]
    RL --> API["ASP.NET Core 10 Minimal API"]
    API --> Svc["ShortLinkService"]
    Svc --> Cache["IMemoryCache (RAM)"]
    Svc --> Repo["IShortLinkRepository"]
    Repo --> Disk["Atomik JSON Depo (links.json)"]
```

## API Uç Noktaları (Endpoints)

| Metot | Yol | Açıklama | Durum Kodları |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/health` | Servis sağlık kontrolü | `200` |
| `GET` | `/api/metrics` | Toplam link, tıklama ve Cache isabet oranı | `200` |
| `POST` | `/api/links` | Yeni kısa link oluştur *(Rate Limit korumalı)* | `201`, `400`, `409`, `429` |
| `GET` | `/api/links` | Tüm kısa linkleri listele | `200` |
| `GET` | `/api/links/{code}/analytics` | Linkin cihaz/tarayıcı/tarih analitiğini getir | `200`, `404` |
| `DELETE` | `/api/links/{code}` | Linki depodan ve önbellekten sil | `204`, `404` |
| `GET` | `/r/{code}` | Asıl URL'ye yönlendir ve tıklamayı kaydet | `302`, `404`, `410` |

## Kurulum ve Çalıştırma

### 1. Lokal Çalıştırma (.NET 10 SDK)

```bash
dotnet run --project src/ShortLinkAnalytics/ShortLinkAnalytics.csproj --urls http://localhost:5000
```

Ardından tarayıcıda aç: `http://localhost:5000`

### 2. Otomatik Testleri Çalıştırma

```bash
dotnet run --project tests/ShortLinkAnalytics.Tests/ShortLinkAnalytics.Tests.csproj
```

### 3. Docker ile Çalıştırma

```bash
docker build -t shortlink-analytics .
docker run -p 8080:8080 shortlink-analytics
```

## Proje Yapısı

```text
ShortLinkAnalytics/
├── src/ShortLinkAnalytics/
│   ├── Models/ShortLinkModels.cs      # Veri modelleri ve DTO'lar
│   ├── Services/
│   │   ├── ShortCodeGenerator.cs      # Base62 kod üretimi ve URL güvenlik doğrulaması
│   │   ├── UserAgentParser.cs         # Cihaz ve tarayıcı analizi
│   │   ├── ShortLinkRepository.cs     # IShortLinkRepository + thread-safe atomik depolama
│   │   └── ShortLinkService.cs        # İş mantığı, Cache-Aside ve analitik hesaplama
│   ├── wwwroot/index.html             # Yönetim paneli ve canlı API günlüğü
│   └── Program.cs                     # DI, Rate Limiter ve Minimal API uç noktaları
├── tests/ShortLinkAnalytics.Tests/    # 8 otomatik birim/entegrasyon testi
└── Dockerfile                         # Multi-stage Docker yapılandırması
```
