using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Windows.Storage.Streams;

namespace Bowen.WinUI.Services;

/// <summary>
/// 海报远程图片加载器：带内存字节缓存、并发限流、同 URL 去重与失败重试。
/// </summary>
/// <remarks>
/// 替代直接调用 <c>CanvasBitmap.LoadAsync(device, uri)</c>：
/// 避免切换亮/暗色或字体时反复从公网重下同一批封面，也避免并发拉取多张图时被限流或瞬时抖动导致封面变成灰色占位块。
/// </remarks>
internal static class PosterImageLoader
{
    private const int MaxCacheEntries = 64;
    private const int MaxConcurrency = 4;
    private const int MaxAttempts = 3;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        MaxConnectionsPerServer = MaxConcurrency,
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
    };

    private static readonly SemaphoreSlim ConcurrencyGate = new(MaxConcurrency, MaxConcurrency);
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> CacheOrder = new();
    private static readonly ConcurrentDictionary<string, Task<byte[]?>> InFlight = new(StringComparer.Ordinal);

    public static async Task<CanvasBitmap?> TryLoadAsync(
        CanvasDevice device,
        Uri? uri,
        CancellationToken cancellationToken = default)
    {
        if (uri is null)
        {
            return null;
        }

        if (uri.IsFile || !IsHttpUri(uri))
        {
            try
            {
                return await CanvasBitmap.LoadAsync(device, uri);
            }
            catch (Exception)
            {
                return null;
            }
        }

        try
        {
            var bytes = await GetBytesAsync(uri, cancellationToken);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            return await CanvasBitmap.LoadAsync(device, stream);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool IsHttpUri(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static async Task<byte[]?> GetBytesAsync(Uri uri, CancellationToken cancellationToken)
    {
        var key = uri.AbsoluteUri;
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // 同一个 URL 并发请求合并为一次下载（例如月报主封面与专辑墙第一张往往相同）。
        var task = InFlight.GetOrAdd(key, _ => DownloadWithRetryAsync(uri));
        try
        {
            var bytes = await task.WaitAsync(cancellationToken);
            if (bytes is { Length: > 0 })
            {
                StoreInCache(key, bytes);
            }

            return bytes;
        }
        finally
        {
            if (task.IsCompleted)
            {
                InFlight.TryRemove(new KeyValuePair<string, Task<byte[]?>>(key, task));
            }
        }
    }

    private static async Task<byte[]?> DownloadWithRetryAsync(Uri uri)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            await ConcurrencyGate.WaitAsync();
            try
            {
                using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                if (response.IsSuccessStatusCode)
                {
                    var data = await response.Content.ReadAsByteArrayAsync();
                    if (data.Length > 0)
                    {
                        return data;
                    }
                }
            }
            catch (Exception)
            {
                // 失败进入退避重试。
            }
            finally
            {
                ConcurrencyGate.Release();
            }

            if (attempt < MaxAttempts)
            {
                await Task.Delay(attempt * 200);
            }
        }

        return null;
    }

    private static void StoreInCache(string key, byte[] bytes)
    {
        if (Cache.TryAdd(key, bytes))
        {
            CacheOrder.Enqueue(key);
            while (Cache.Count > MaxCacheEntries && CacheOrder.TryDequeue(out var oldest))
            {
                Cache.TryRemove(oldest, out _);
            }
        }
    }
}
