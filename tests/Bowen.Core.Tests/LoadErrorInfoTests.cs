using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Diagnostics;
using Bowen.WinUI.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 统一加载错误模型 <see cref="LoadErrorInfo"/> 与列表首屏/翻页失败状态。
/// </summary>
public sealed class LoadErrorInfoTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void FromException_SocketHostNotFound_UsesWinSockCodeAndDetailedDiagnostics()
    {
        var ex = new HttpRequestException(
            "不知道这样的主机。 (bd-api.kuwo.cn:443)",
            new SocketException((int)SocketError.HostNotFound));

        var info = LoadErrorInfo.FromException(ex);

        Assert.Equal(LoadErrorKind.Network, info.Kind);
        Assert.Equal("网络连接失败", info.Title);
        Assert.Equal("WSA 11001", info.Code);
        Assert.Equal("无法解析服务器地址", info.Reason);
        Assert.Equal("WSA 11001 · 无法解析服务器地址", info.BriefText);
        Assert.Contains("系统网络码：HostNotFound (11001)", info.DetailText, StringComparison.Ordinal);
        Assert.Contains("SocketException", info.DetailText, StringComparison.Ordinal);
        Assert.DoesNotContain("标题：", info.DetailText, StringComparison.Ordinal);
    }

    [Fact]
    public void FromException_Timeout_ClassifiesAsTimeout()
    {
        var ex = new TimeoutException("https://bd-api.kuwo.cn/api/service/home/index 在 15 秒内没有完成");

        var info = LoadErrorInfo.FromException(ex);

        Assert.Equal(LoadErrorKind.Timeout, info.Kind);
        Assert.Equal("请求超时", info.Title);
        Assert.Equal("TIMEOUT", info.Code);
    }

    [Fact]
    public void FromException_HttpStatus_ClassifiesAsServerWithStatusCode()
    {
        var ex = new HttpRequestException("返回 HTTP 502", inner: null, HttpStatusCode.BadGateway);

        var info = LoadErrorInfo.FromException(ex);

        Assert.Equal(LoadErrorKind.Server, info.Kind);
        Assert.Equal("HTTP 502", info.Code);
        Assert.Equal("网关错误", info.Reason);
    }

    [Fact]
    public void FromException_BodianApiException_RedactsCredentialsAndKeepsApiCode()
    {
        var ex = new BodianApiException(
            BodianErrorCode.Unknown,
            50001,
            "service/playlist/userCreate",
            "token=secret_value_123 服务忙",
            "req-42");

        var info = LoadErrorInfo.FromException(ex);

        Assert.Equal(LoadErrorKind.Server, info.Kind);
        Assert.Equal("API 50001", info.Code);
        Assert.DoesNotContain("secret_value_123", info.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("secret_value_123", info.DetailText, StringComparison.Ordinal);
        Assert.Contains("req-42", info.DetailText, StringComparison.Ordinal);
        Assert.Contains("service/playlist/userCreate", info.DetailText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PagedList_FirstPageFailure_ShowsInitialErrorAndClearsStatusText()
    {
        var list = new PagedList<int>(
            (_, _) => throw new HttpRequestException("dns", new SocketException((int)SocketError.HostNotFound)),
            NullLogger.Instance,
            "测试列表",
            "暂无内容");

        await list.ReloadAsync(Ct);

        Assert.True(list.LoadFailed);
        Assert.True(list.ShowInitialError);
        Assert.False(list.ShowRetry);
        Assert.NotNull(list.Error);
        Assert.Equal("WSA 11001", list.Error!.Code);
        Assert.Equal("", list.StatusText);
    }

    [Fact]
    public async Task PagedList_NextPageFailure_KeepsItemsAndUsesFooterRetryInsteadOfInitialError()
    {
        var calls = 0;
        var list = new PagedList<int>(
            (cursor, _) =>
            {
                if (calls++ == 0)
                {
                    return Task.FromResult(new PagedResult<int>([1, 2], cursor.Offset, cursor.PageSize, null));
                }

                throw new TimeoutException("超时");
            },
            NullLogger.Instance,
            "测试列表",
            "暂无内容");

        await list.ReloadAsync(Ct);
        await list.LoadMoreAsync(Ct);

        Assert.True(list.LoadFailed);
        Assert.False(list.ShowInitialError);
        Assert.True(list.ShowRetry);
        Assert.Equal([1, 2], list.Items);
        Assert.Equal("2 项", list.StatusText);
    }

    [Fact]
    public async Task PagedList_LoadingStates_DistinguishInitialLoadAndLoadMore()
    {
        var firstGate = new TaskCompletionSource<PagedResult<int>>();
        var secondGate = new TaskCompletionSource<PagedResult<int>>();
        var calls = 0;

        var list = new PagedList<int>(
            (_, _) => calls++ == 0 ? firstGate.Task : secondGate.Task,
            NullLogger.Instance,
            "测试列表",
            "暂无内容");

        var firstTask = list.ReloadAsync(Ct);
        Assert.True(list.ShowInitialLoading);
        Assert.False(list.ShowLoadingMore);

        firstGate.SetResult(new PagedResult<int>([1, 2], 0, 2, null));
        await firstTask;
        Assert.False(list.ShowInitialLoading);
        Assert.False(list.ShowLoadingMore);

        var secondTask = list.LoadMoreAsync(Ct);
        Assert.False(list.ShowInitialLoading);
        Assert.True(list.ShowLoadingMore);

        secondGate.SetResult(new PagedResult<int>([3], 2, 2, null));
        await secondTask;
        Assert.False(list.ShowInitialLoading);
        Assert.False(list.ShowLoadingMore);
    }
}
