namespace Bowen.WinUI.Services;

/// <summary>系统剪贴板。抽出来是为了让 ViewModel 不直接依赖 WinUI 的静态 API。</summary>
public interface IClipboardService
{
    /// <summary>把文本放进剪贴板。失败时抛异常，由调用方决定怎么提示。</summary>
    void SetText(string text);

    /// <summary>
    /// 同时写入一张 PNG 与一段文本。
    /// </summary>
    /// <remarks>
    /// 歌词海报的「复制图片」需要图片和分享链接各一份：进聊天工具贴图，进记事本贴链接。
    /// </remarks>
    Task SetImageAndTextAsync(byte[] png, string text);

    /// <summary>只把一张图片放进剪贴板；评论图片复制用。</summary>
    Task SetImageAsync(byte[] image);
}
