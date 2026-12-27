using System.Runtime.InteropServices.WindowsRuntime;
using Bowen.Core.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Bowen.WinUI.Media;

/// <summary>评论头像复用封面磁盘缓存，内存中最多保留 32 张小图。</summary>
internal static class CommentAvatarCache
{
    private const int Size = 128;
    private const int Capacity = 32;
    private static readonly OrderedDictionary<Uri, WriteableBitmap> Images = new();
    private static readonly SemaphoreSlim DecodeGate = new(2);
    private static int _generation;

    public static void Clear()
    {
        _generation++;
        Images.Clear();
    }

    public static WriteableBitmap? Find(Uri uri)
    {
        if (!Images.Remove(uri, out var image)) return null;
        Images.Add(uri, image);
        return image;
    }

    public static async Task<BitmapSource?> LoadAsync(Uri uri, CancellationToken token)
    {
        var generation = _generation;
        token.ThrowIfCancellationRequested();
        // 快速划过时先保留姓名占位，容器复用后不再为旧行发起请求。
        await Task.Delay(80, token);
        if (Find(uri) is { } cached) return cached;
        var source = CoverArtUrl.Jpeg(uri, Size)!;
        var path = await CoverImageCache.FindOrDownloadAsync(source, Size).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (path is not null)
        {
            await DecodeGate.WaitAsync(token);
            try
            {
                if (Find(uri) is { } existing) return existing;
                var pixels = await Task.Run(() => DecodeAsync(path, token), token);
                token.ThrowIfCancellationRequested();
                var image = new WriteableBitmap(pixels.Width, pixels.Height);
                using (var output = image.PixelBuffer.AsStream()) output.Write(pixels.Bytes);
                image.Invalidate();
                if (generation == _generation)
                {
                    Images[uri] = image;
                    if (Images.Count > Capacity) Images.RemoveAt(0);
                }
                return image;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // 文件在读取前被清理或格式不支持时使用通用封面回退路径。
            }
            finally { DecodeGate.Release(); }
        }

        token.ThrowIfCancellationRequested();
        var fallback = CoverImageCache.Get(uri, Size);
        return fallback is not null && CoverImageCache.TryGetSettlement(fallback) is { } ready
            && await ready.WaitAsync(token) ? fallback : null;
    }

    private static async Task<(int Width, int Height, byte[] Bytes)> DecodeAsync(string path, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        var scale = Math.Min(1, Size / (double)Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var width = Math.Max(1U, (uint)Math.Round(decoder.PixelWidth * scale));
        var height = Math.Max(1U, (uint)Math.Round(decoder.PixelHeight * scale));
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = width, ScaledHeight = height },
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(token);
        if (decoder.OrientedPixelWidth != decoder.PixelWidth) (width, height) = (height, width);
        return ((int)width, (int)height, pixels.DetachPixelData());
    }
}
