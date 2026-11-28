namespace Bowen.Core.Models;

/// <summary>
/// 听歌识曲模式。对应请求体 <c>type</c> 字段的取值。
/// </summary>
public enum MusicRecognizeMode
{
    /// <summary>原声识曲（系统内录、麦克风外放、本地音频文件），请求体 <c>type="0"</c>。</summary>
    Standard = 0,

    /// <summary>哼唱识曲（麦克风人声清唱/哼调），请求体 <c>type="1"</c>。</summary>
    Humming = 1,
}
