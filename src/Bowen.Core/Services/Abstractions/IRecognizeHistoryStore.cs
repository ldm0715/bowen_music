using Bowen.Core.Models;

namespace Bowen.Core.Services.Abstractions;

/// <summary>
/// 听歌识曲的本地历史记录（按账号隔离，纯本地持久化）。
/// </summary>
public interface IRecognizeHistoryStore
{
    /// <summary>按识别时间倒序返回最近记录，无记录时返回空集合。</summary>
    Task<IReadOnlyList<RecognizeHistoryEntry>> GetRecentAsync(
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>记录一次识曲命中的曲目列表（同曲去重并提到最前）。</summary>
    Task RecordAsync(IReadOnlyList<Track> tracks, CancellationToken cancellationToken = default);

    /// <summary>删除指定曲目的识别历史。</summary>
    Task RemoveAsync(long musicId, CancellationToken cancellationToken = default);

    /// <summary>清空全部识别历史并落盘。</summary>
    Task ClearAsync(CancellationToken cancellationToken = default);
}
