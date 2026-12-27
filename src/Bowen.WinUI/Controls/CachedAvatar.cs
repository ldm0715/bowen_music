using Bowen.WinUI.Media;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Bowen.WinUI.Controls;

/// <summary>缓存位图填充完成后再切换头像，等待期间保留姓名占位。</summary>
public static class CachedAvatar
{
    public static readonly DependencyProperty CommentUriProperty = DependencyProperty.RegisterAttached(
        "CommentUri", typeof(Uri), typeof(CachedAvatar), new PropertyMetadata(null, OnCommentUriChanged));

    private static readonly DependencyProperty RequestProperty = DependencyProperty.RegisterAttached(
        "Request", typeof(object), typeof(CachedAvatar), new PropertyMetadata(null));

    public static Uri? GetCommentUri(DependencyObject target) => (Uri?)target.GetValue(CommentUriProperty);

    public static void SetCommentUri(DependencyObject target, Uri? uri) => target.SetValue(CommentUriProperty, uri);

    private static void OnCommentUriChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not PersonPicture avatar) return;
        CancelRequest(avatar);
        avatar.ProfilePicture = args.NewValue is Uri key ? CommentAvatarCache.Find(key) : null;
        if (args.OldValue is null && args.NewValue is not null)
        {
            avatar.Loaded += OnAvatarLoaded;
            avatar.Unloaded += OnAvatarUnloaded;
        }
        else if (args.NewValue is null)
        {
            avatar.Loaded -= OnAvatarLoaded;
            avatar.Unloaded -= OnAvatarUnloaded;
        }
        if (avatar.IsLoaded && avatar.ProfilePicture is null && args.NewValue is Uri uri)
            _ = LoadCommentAvatarAsync(avatar, uri);
    }

    private static void OnAvatarLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is PersonPicture { ProfilePicture: null } avatar && GetCommentUri(avatar) is { } uri)
            _ = LoadCommentAvatarAsync(avatar, uri);
    }

    private static void OnAvatarUnloaded(object sender, RoutedEventArgs args) => CancelRequest((PersonPicture)sender);

    private static void CancelRequest(PersonPicture avatar)
    {
        if (avatar.GetValue(RequestProperty) is not CancellationTokenSource request) return;
        avatar.ClearValue(RequestProperty);
        request.Cancel();
    }

    private static async Task LoadCommentAvatarAsync(PersonPicture avatar, Uri uri)
    {
        if (avatar.GetValue(RequestProperty) is not null) return;
        using var request = new CancellationTokenSource();
        avatar.SetValue(RequestProperty, request);
        try
        {
            var image = await CommentAvatarCache.LoadAsync(uri, request.Token);
            if (!request.IsCancellationRequested && GetCommentUri(avatar) == uri) avatar.ProfilePicture = image;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (Application.Current.Resources["BowenLoggerFactory"] is ILoggerFactory factory)
                factory.CreateLogger("CachedAvatar").LogDebug("评论头像加载失败，错误码 {Code}", exception.HResult);
        }
        finally
        {
            if (ReferenceEquals(avatar.GetValue(RequestProperty), request)) avatar.ClearValue(RequestProperty);
        }
    }

    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(ImageSource), typeof(CachedAvatar), new PropertyMetadata(null, OnSourceChanged));

    public static ImageSource? GetSource(DependencyObject target) => (ImageSource?)target.GetValue(SourceProperty);

    public static void SetSource(DependencyObject target, ImageSource? source) => target.SetValue(SourceProperty, source);

    private static void OnSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not PersonPicture avatar) return;
        var source = args.NewValue as ImageSource;
        if (source is not BitmapImage bitmap || CoverImageCache.TryGetSettlement(bitmap) is not { } ready)
        {
            avatar.ProfilePicture = source;
            return;
        }

        if (ready.IsCompletedSuccessfully)
        {
            avatar.ProfilePicture = ready.Result ? bitmap : null;
            return;
        }

        avatar.ProfilePicture = null;
        _ = ShowWhenReadyAsync(avatar, bitmap, ready);
    }

    private static async Task ShowWhenReadyAsync(PersonPicture avatar, BitmapImage bitmap, Task<bool> ready)
    {
        // 同一容器可能已经滚到另一位歌手，旧请求不能覆盖新绑定。
        if (await ready && ReferenceEquals(GetSource(avatar), bitmap))
            avatar.ProfilePicture = bitmap;
    }
}
