using System.Text.Json;
using Bowen.Core.Models;
using Bowen.Core.Services.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.Core.Services.Implementations;

/// <inheritdoc cref="IRecognizeHistoryStore" />
public sealed class JsonRecognizeHistoryStore : IRecognizeHistoryStore
{
    /// <summary>与手机端一致，最多保留 200 条识别历史。</summary>
    public const int DefaultCapacity = 200;

    private readonly string? _explicitPath;
    private readonly ICurrentAccount? _account;
    private readonly string _rootDirectory;
    private readonly TimeProvider _clock;
    private readonly ILogger<JsonRecognizeHistoryStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private List<RecognizeHistoryEntry>? _entries;
    private string? _loadedPath;

    public JsonRecognizeHistoryStore(
        string? path = null,
        TimeProvider? clock = null,
        ILogger<JsonRecognizeHistoryStore>? logger = null,
        int capacity = DefaultCapacity,
        ICurrentAccount? account = null,
        string? rootDirectory = null)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "容量必须是正数");
        }

        _explicitPath = path;
        _account = account;
        _rootDirectory = rootDirectory ?? AppPaths.LocalAppData;
        _clock = clock ?? TimeProvider.System;
        _logger = logger ?? NullLogger<JsonRecognizeHistoryStore>.Instance;
        Capacity = capacity;
    }

    public int Capacity { get; }

    private string ResolvePath() => _explicitPath ?? AppPaths.AccountFilePath(
        _account?.Scope ?? AppPaths.AnonymousScope, AppPaths.RecognizeHistoryFileName, _rootDirectory);

    public async Task<IReadOnlyList<RecognizeHistoryEntry>> GetRecentAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return [];
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await LoadAsync(cancellationToken).ConfigureAwait(false);
            return entries.Count <= limit ? [.. entries] : [.. entries.Take(limit)];
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RecordAsync(IReadOnlyList<Track> tracks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count == 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await LoadAsync(cancellationToken).ConfigureAwait(false);
            var now = _clock.GetUtcNow();

            // 逆序插入以保持传入列表中靠前的命中结果排在最顶。
            for (var i = tracks.Count - 1; i >= 0; i--)
            {
                var track = tracks[i];
                if (track is null || track.Id <= 0)
                {
                    continue;
                }

                entries.RemoveAll(e => e.MusicId == track.Id);
                entries.Insert(0, RecognizeHistoryEntry.From(track, now));
            }

            if (entries.Count > Capacity)
            {
                entries.RemoveRange(Capacity, entries.Count - Capacity);
            }

            await SaveAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(long musicId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await LoadAsync(cancellationToken).ConfigureAwait(false);
            if (entries.RemoveAll(e => e.MusicId == musicId) > 0)
            {
                await SaveAsync(entries, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _entries = [];
            await SaveAsync(_entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<RecognizeHistoryEntry>> LoadAsync(CancellationToken cancellationToken)
    {
        var path = ResolvePath();

        if (_entries is not null && path == _loadedPath)
        {
            return _entries;
        }

        _loadedPath = path;

        if (!File.Exists(path))
        {
            return _entries = [];
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize(bytes, RecognizeHistoryJsonContext.Default.ListRecognizeHistoryEntry);

            List<RecognizeHistoryEntry> entries = loaded is null
                ? []
                : [.. loaded.OrderByDescending(e => e.RecognizedAt)];

            if (entries.Count > Capacity)
            {
                entries.RemoveRange(Capacity, entries.Count - Capacity);
                await SaveAsync(entries, cancellationToken).ConfigureAwait(false);
            }

            return _entries = entries;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "识曲历史读取失败，按空历史继续：{Path}", path);
            return _entries = [];
        }
    }

    private async Task SaveAsync(List<RecognizeHistoryEntry> entries, CancellationToken cancellationToken)
    {
        var path = ResolvePath();

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(
                entries,
                RecognizeHistoryJsonContext.Default.ListRecognizeHistoryEntry);

            var temporary = path + ".tmp";
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
            _loadedPath = path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "识曲历史写入失败：{Path}", path);
        }
    }
}
