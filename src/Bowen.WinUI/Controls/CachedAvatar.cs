using Bowen.WinUI.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Bowen.WinUI.Controls;

/// <summary>缓存位图填充完成后再切换头像，等待期间保留姓名占位。</summary>
public static class CachedAvatar
{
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
