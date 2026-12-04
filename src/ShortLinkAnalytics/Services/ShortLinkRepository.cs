using System.Text.Json;
using ShortLinkAnalytics.Models;

namespace ShortLinkAnalytics.Services;

/// <summary>
/// Veri depolama sözleşmesi (Repository Pattern).
/// İleride JSON yerine SQL Server veya PostgreSQL'e geçmek için sadece bu arayüzü uygulayan yeni bir sınıf yazmak yeterlidir.
/// </summary>
public interface IShortLinkRepository
{
    Task<ShortLink?> GetByCodeAsync(string shortCode);
    Task<IReadOnlyList<ShortLink>> GetAllAsync();
    Task<bool> ExistsAsync(string shortCode);
    Task AddAsync(ShortLink link);
    Task AddClickAsync(string shortCode, ClickEvent clickEvent);
    Task<bool> DeleteAsync(string shortCode);
}

/// <summary>
/// Thread-safe (eşzamanlı erişime güvenli) ve atomik dosya yazılı JSON deposu.
/// </summary>
public sealed class JsonFileShortLinkRepository : IShortLinkRepository
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, ShortLink> _store = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public JsonFileShortLinkRepository(string filePath)
    {
        _filePath = filePath;
        LoadFromDisk();
    }

    private void LoadFromDisk()
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (!File.Exists(_filePath))
        {
            return;
        }

        var json = File.ReadAllText(_filePath);
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        var items = JsonSerializer.Deserialize<List<ShortLink>>(json, JsonOptions);
        if (items is null)
        {
            return;
        }

        foreach (var item in items)
        {
            _store[item.ShortCode] = item;
        }
    }

    private async Task PersistAsync()
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempFile = _filePath + ".tmp";
        var json = JsonSerializer.Serialize(_store.Values.ToList(), JsonOptions);
        await File.WriteAllTextAsync(tempFile, json);
        File.Move(tempFile, _filePath, overwrite: true);
    }

    public async Task<ShortLink?> GetByCodeAsync(string shortCode)
    {
        await _lock.WaitAsync();
        try
        {
            return _store.TryGetValue(shortCode, out var link) ? link : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<IReadOnlyList<ShortLink>> GetAllAsync()
    {
        await _lock.WaitAsync();
        try
        {
            return _store.Values
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> ExistsAsync(string shortCode)
    {
        await _lock.WaitAsync();
        try
        {
            return _store.ContainsKey(shortCode);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddAsync(ShortLink link)
    {
        await _lock.WaitAsync();
        try
        {
            _store[link.ShortCode] = link;
            await PersistAsync();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddClickAsync(string shortCode, ClickEvent clickEvent)
    {
        await _lock.WaitAsync();
        try
        {
            if (_store.TryGetValue(shortCode, out var link))
            {
                link.Clicks.Add(clickEvent);
                await PersistAsync();
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> DeleteAsync(string shortCode)
    {
        await _lock.WaitAsync();
        try
        {
            if (!_store.Remove(shortCode))
            {
                return false;
            }

            await PersistAsync();
            return true;
        }
        finally
        {
            _lock.Release();
        }
    }
}
