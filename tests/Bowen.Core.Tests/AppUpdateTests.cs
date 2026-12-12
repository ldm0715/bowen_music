using System.Net;
using Bowen.Core.Models;
using Bowen.Core.Services.Implementations;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 检查更新。**零真实网络** —— 处理器是桩，解析走静态纯函数。
/// </summary>
public sealed class AppUpdateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Version Current => new(0, 1, 0);

    private static AppUpdateOptions Configured => new()
    {
        Owner = "someone",
        Repository = "bodian",
        ProjectUrl = "https://github.com/someone/bodian",
    };

    private const string LatestRelease = """
        { "tag_name": "v0.2.0", "html_url": "https://github.com/someone/bodian/releases/tag/v0.2.0" }
        """;

    /// <summary>形状照抄真实响应（2026-10-14 取自已发布的 v0.1.0）。</summary>
    private const string LatestReleaseWithAssets = """
        {
          "tag_name": "v0.2.0",
          "html_url": "https://github.com/someone/bodian/releases/tag/v0.2.0",
          "body": "## 0.2.0 — 2026-10-14\r\n\r\n这一版的概要。\r\n\r\n### 新增\r\n\r\n- **下载** —— 应用内下安装包。\r\n\r\n### 校验\r\n\r\n| 文件 | SHA-256 |\n| --- | --- |\n| `BowenMusic_0.2.0_x64_setup.exe` | `aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa` |\r\n| `BowenMusic_0.2.0_x64_portable.zip` | `bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb` |\r\n",
          "assets": [
            {
              "name": "BowenMusic_0.2.0_x64_setup.exe",
              "size": 52222873,
              "digest": "sha256:1111111111111111111111111111111111111111111111111111111111111111",
              "browser_download_url": "https://github.com/someone/bodian/releases/download/v0.2.0/BowenMusic_0.2.0_x64_setup.exe"
            },
            {
              "name": "BowenMusic_0.2.0_x64_portable.zip",
              "size": 73084927,
              "browser_download_url": "https://github.com/someone/bodian/releases/download/v0.2.0/BowenMusic_0.2.0_x64_portable.zip"
            }
          ]
        }
        """;

    // ── 配置 ───────────────────────────────────────────────────────────────

    [Fact]
    public void DefaultOptions_PointAtThePublicRepository()
    {
        // 应用实际使用的就是这份配置，「关于」页两个按钮的可用性由它决定。
        // 改了官网或仓库地址这里会红 —— 这条就是防止配置点和测试各说各话。
        Assert.True(AppUpdateOptions.Default.IsConfigured);
        Assert.Equal(
            "https://api.github.com/repos/ldm0715/bowen_music/releases/latest",
            AppUpdateOptions.Default.ReleaseApiUri!.AbsoluteUri);
        Assert.Equal(
            "https://bowen.gcnanmu3125.cyou/",
            AppUpdateOptions.Default.ProjectUri!.AbsoluteUri);
        Assert.Equal(
            "https://github.com/ldm0715/bowen_music",
            AppUpdateOptions.Default.RepositoryUri!.AbsoluteUri);
        Assert.Equal(
            "https://github.com/ldm0715/bowen_music/releases/latest",
            AppUpdateOptions.Default.ReleasePageUri!.AbsoluteUri);
    }

    [Fact]
    public void BlankOptions_AreNotConfigured()
    {
        // 空配置这条路必须留着：测试与本地私有构建会把它换进去。
        var blank = new AppUpdateOptions();
        Assert.False(blank.IsConfigured);
        Assert.Null(blank.ReleaseApiUri);
        Assert.Null(blank.ReleasePageUri);
        Assert.Null(blank.ProjectUri);
    }

    [Fact]
    public void ConfiguredOptions_ProduceTheReleaseApiUri()
    {
        Assert.True(Configured.IsConfigured);
        Assert.Equal(
            "https://api.github.com/repos/someone/bodian/releases/latest",
            Configured.ReleaseApiUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Check_WhenNotConfigured_ReturnsNotConfiguredWithoutAnyRequest()
    {
        var handler = StubHandler.Responding(OK(LatestRelease));
        // 显式传空配置：不能靠「Default 恰好是空的」来摆出未配置状态，
        // Default 指向公开仓库，那样这条用例会变成在测已配置的分支。
        using var service = new GitHubReleaseUpdateService(handler, new AppUpdateOptions());

        var result = await service.CheckAsync(Current, Ct);

        Assert.Equal(AppUpdateStatus.NotConfigured, result.Status);
        Assert.NotEmpty(result.Message);

        // ★ 一条出站请求都不能发。这条是刻意验证的：未配置时进程不该产生任何网络活动。
        Assert.Equal(0, handler.RequestCount);
    }

    // ── 解析 ───────────────────────────────────────────────────────────────

    [Fact]
    public void Parse_NewerTag_ReportsAnUpdate()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease(LatestRelease, Current, "");

        Assert.Equal(AppUpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal(new Version(0, 2, 0), result.LatestVersion);
        Assert.Equal("https://github.com/someone/bodian/releases/tag/v0.2.0", result.ReleasePageUri!.AbsoluteUri);

        // 老的响应里没有 assets / body，不该因此炸掉。
        Assert.Empty(result.Assets);
        Assert.Empty(result.ReleaseNotes);
    }

    [Fact]
    public void Parse_TagWithoutTheVPrefix_StillParses()
    {
        var json = """{ "tag_name": "0.3.1" }""";

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, Current, "https://example.invalid/dl");

        Assert.Equal(AppUpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal(new Version(0, 3, 1), result.LatestVersion);

        // 没有 html_url 时退回给它的地址。
        Assert.Equal("https://example.invalid/dl", result.ReleasePageUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("v0.1.0")]
    [InlineData("v0.0.9")]
    [InlineData("0.1.0")]
    public void Parse_SameOrOlderTag_ReportsUpToDate(string tag)
    {
        var json = $$"""{ "tag_name": "{{tag}}" }""";

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, Current, "");

        Assert.Equal(AppUpdateStatus.UpToDate, result.Status);
        Assert.Contains("0.1.0", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_BrokenJson_FailsWithoutThrowing()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease("{ not json", Current, "");

        Assert.Equal(AppUpdateStatus.Failed, result.Status);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    public void Parse_MissingTagName_FailsWithoutThrowing()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease("""{ "name": "v0.2.0" }""", Current, "");

        Assert.Equal(AppUpdateStatus.Failed, result.Status);
    }

    [Fact]
    public void Parse_UnparseableVersion_FailsWithoutThrowing()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease("""{ "tag_name": "nightly" }""", Current, "");

        Assert.Equal(AppUpdateStatus.Failed, result.Status);
        Assert.Contains("nightly", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_NoUsableReleasePage_FailsInsteadOfHandingOutABrokenLink()
    {
        var json = """{ "tag_name": "v9.9.9" }""";

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, Current, fallbackReleasePageUrl: "");

        Assert.Equal(AppUpdateStatus.Failed, result.Status);
    }

    // ── 产物与正文 ─────────────────────────────────────────────────────────

    [Fact]
    public void Parse_ReadsAssetsWithSizeAndUrl()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease(LatestReleaseWithAssets, Current, "");

        Assert.Equal(2, result.Assets.Count);

        var setup = result.Assets[0];
        Assert.Equal("BowenMusic_0.2.0_x64_setup.exe", setup.Name);
        Assert.Equal(52222873, setup.SizeBytes);
        Assert.Equal(
            "https://github.com/someone/bodian/releases/download/v0.2.0/BowenMusic_0.2.0_x64_setup.exe",
            setup.DownloadUri.AbsoluteUri);
    }

    [Fact]
    public void Parse_PrefersTheDigestFieldForTheChecksum()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease(LatestReleaseWithAssets, Current, "");

        // 正文表格里写的是 aaaa…，接口的 digest 是 1111…。取接口那个。
        Assert.Equal(new string('1', 64), result.Assets[0].Sha256);
    }

    [Fact]
    public void Parse_FallsBackToTheBodyTableWhenTheDigestIsMissing()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease(LatestReleaseWithAssets, Current, "");

        // 第二个资产没有 digest 字段，只能从正文那张表里取。
        Assert.Equal(new string('b', 64), result.Assets[1].Sha256);
    }

    [Fact]
    public void Parse_ReadsTheReleaseNotesBody()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease(LatestReleaseWithAssets, Current, "");

        Assert.Contains("这一版的概要。", result.ReleaseNotes, StringComparison.Ordinal);

        // 正文原样交出去（渲染是界面的事），所以校验段这里还在。
        Assert.Contains("| 文件 | SHA-256 |", result.ReleaseNotes, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_SkipsAssetsThatAreMissingRequiredFields()
    {
        var json = """
            {
              "tag_name": "v9.9.9",
              "html_url": "https://example.invalid/r",
              "assets": [
                { "name": "no-url.exe" },
                { "browser_download_url": "https://example.invalid/no-name" },
                { "name": "ok.exe", "browser_download_url": "https://example.invalid/ok.exe", "size": 7 }
              ]
            }
            """;

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, Current, "");

        // 一条坏条目不该把整次检查拖垮，剩下的仍然可用。
        var asset = Assert.Single(result.Assets);
        Assert.Equal("ok.exe", asset.Name);
        Assert.Equal(7, asset.SizeBytes);
    }

    // ── 挑哪个包 ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Uninstall.exe", true, AppInstallKind.Installed)]
    [InlineData("Uninstall.exe", false, AppInstallKind.Portable)]
    [InlineData("coreclr.dll", false, AppInstallKind.Portable)]
    public void InstallKind_IsDecidedByTheUninstallerPresence(
        string probe, bool present, AppInstallKind expected)
    {
        // 便携包里不会有 Uninstall.exe（那是 NSIS 装完写进去的），所以这一个判据就够了。
        Assert.Equal(expected, AppInstallKindDetector.Detect(name => name == probe && present));
    }

    [Fact]
    public void AssetPicker_GivesTheInstallerOnlyForInstalledBuilds()
    {
        var result = GitHubReleaseUpdateService.ParseLatestRelease(LatestReleaseWithAssets, Current, "");

        var installer = AppUpdateAssetPicker.Select(AppInstallKind.Installed, result.Assets);
        Assert.NotNull(installer);
        Assert.Equal("BowenMusic_0.2.0_x64_setup.exe", installer.Name);

        // 便携版一律不代下：那条路是「解压覆盖」，应用做不了，只引导去发布页。
        Assert.Null(AppUpdateAssetPicker.Select(AppInstallKind.Portable, result.Assets));
    }

    [Fact]
    public void AssetPicker_ReturnsNullWhenTheReleaseHasNoInstaller()
    {
        var onlyPortable = new AppUpdateAsset[]
        {
            new("BowenMusic_0.2.0_x64_portable.zip", 1, new Uri("https://example.invalid/a.zip")),
        };

        Assert.Null(AppUpdateAssetPicker.Select(AppInstallKind.Installed, onlyPortable));
    }

    // ── 跳过此版本 ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("0.2.0", "0.2.0", true)]
    [InlineData("0.2.0", "0.1.0", true)]   // 跳过的版本比现在查到的还新：一样不提示
    [InlineData("0.2.0", "0.3.0", false)]  // 更新的一版出来了，得重新提示
    [InlineData("", "0.2.0", false)]
    [InlineData("garbage", "0.2.0", false)] // 坏字符串当作没跳过，宁可多提示一次
    public void SkippedVersion_SuppressesOnlyUpToThatVersion(
        string skipped, string latest, bool expected)
    {
        var preferences = new UpdatePreferences(AutoCheck: true, SkippedVersion: skipped);

        Assert.Equal(expected, preferences.IsSkipped(Version.Parse(latest)));
    }

    [Fact]
    public void DefaultPreferences_AutoCheckIsOn()
    {
        // 默认关掉的「检查更新」等于没有 —— 这条是防止有人把默认值改成 false。
        Assert.True(UpdatePreferences.Default.AutoCheck);
        Assert.Empty(UpdatePreferences.Default.SkippedVersion);
    }

    // ── 端到端（处理器仍是桩） ──────────────────────────────────────────────

    [Fact]
    public async Task Check_WhenConfigured_ParsesTheResponse()
    {
        var handler = StubHandler.Responding(OK(LatestRelease));
        using var service = new GitHubReleaseUpdateService(handler, Configured);

        var result = await service.CheckAsync(Current, Ct);

        Assert.Equal(AppUpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Check_OnHttpError_ReportsAFriendlyFailure()
    {
        var handler = StubHandler.Responding(new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var service = new GitHubReleaseUpdateService(handler, Configured);

        var result = await service.CheckAsync(Current, Ct);

        Assert.Equal(AppUpdateStatus.Failed, result.Status);

        // 给用户看的是人话，不是异常串。
        Assert.DoesNotContain("Exception", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_OnNetworkFailure_ReportsAFriendlyFailure()
    {
        var handler = StubHandler.Throwing(new HttpRequestException("断网了"));
        using var service = new GitHubReleaseUpdateService(handler, Configured);

        var result = await service.CheckAsync(Current, Ct);

        Assert.Equal(AppUpdateStatus.Failed, result.Status);
        Assert.DoesNotContain("Exception", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_ShowsThreeSegmentsOnly()
    {
        Assert.Equal("0.1.0", AppUpdateCheckResult.Format(new Version(0, 1, 0, 7)));
        Assert.Equal("1.2.3", AppUpdateCheckResult.Format(new Version(1, 2, 3)));
    }

    [Fact]
    public void Parse_ReleaseList_CollectsAllNewerReleasesAndSkipsDraftsAndPrereleases()
    {
        var json = """
            [
              { "tag_name": "v1.2.0", "draft": true, "html_url": "https://example.invalid/1.2.0", "body": "draft" },
              { "tag_name": "v1.1.1-beta", "prerelease": true, "html_url": "https://example.invalid/beta", "body": "beta" },
              { "tag_name": "v1.1.0", "html_url": "https://example.invalid/1.1.0", "body": "## 1.1.0 — 2026-12-03\n\n最新概要。" },
              { "tag_name": "v1.0.0", "html_url": "https://example.invalid/1.0.0", "body": "## 1.0.0 — 2026-11-29\n\n中间版本概要。" },
              { "tag_name": "v0.10.0", "html_url": "https://example.invalid/0.10.0", "body": "## 0.10.0 — 2026-11-19\n\n当前版本。" }
            ]
            """;

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, new Version(0, 10, 0), "");

        Assert.Equal(AppUpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal(new Version(1, 1, 0), result.LatestVersion);
        Assert.Equal(2, result.PendingReleases.Count);
        Assert.Equal(new Version(1, 1, 0), result.PendingReleases[0].Version);
        Assert.Equal(new Version(1, 0, 0), result.PendingReleases[1].Version);
        Assert.Equal(0, result.OmittedReleaseCount);
    }

    [Fact]
    public void Parse_ReleaseList_CapsDisplayedPendingReleasesAndReportsOmittedCount()
    {
        var json = """
            [
              { "tag_name": "v1.6.0", "html_url": "https://example.invalid/1.6.0", "body": "6" },
              { "tag_name": "v1.5.0", "html_url": "https://example.invalid/1.5.0", "body": "5" },
              { "tag_name": "v1.4.0", "html_url": "https://example.invalid/1.4.0", "body": "4" },
              { "tag_name": "v1.3.0", "html_url": "https://example.invalid/1.3.0", "body": "3" },
              { "tag_name": "v1.2.0", "html_url": "https://example.invalid/1.2.0", "body": "2" },
              { "tag_name": "v1.1.0", "html_url": "https://example.invalid/1.1.0", "body": "1" },
              { "tag_name": "v1.0.0", "html_url": "https://example.invalid/1.0.0", "body": "0" }
            ]
            """;

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, new Version(0, 9, 0), "");

        Assert.Equal(AppUpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal(new Version(1, 6, 0), result.LatestVersion);
        Assert.Equal(5, result.PendingReleases.Count);
        Assert.Equal(2, result.OmittedReleaseCount);
    }

    [Fact]
    public void Parse_ReleaseList_AllOlderOrEqual_ReportsUpToDate()
    {
        var json = """
            [
              { "tag_name": "v1.1.0", "html_url": "https://example.invalid/1.1.0", "body": "x" },
              { "tag_name": "v1.0.0", "html_url": "https://example.invalid/1.0.0", "body": "y" }
            ]
            """;

        var result = GitHubReleaseUpdateService.ParseLatestRelease(json, new Version(1, 1, 0), "");

        Assert.Equal(AppUpdateStatus.UpToDate, result.Status);
    }

    private static HttpResponseMessage OK(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    /// <summary>可编程的 HTTP 桩：要什么响应给什么，并数一数被请求了几次。</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpResponseMessage> _respond;

        private StubHandler(Func<HttpResponseMessage> respond) => _respond = respond;

        public int RequestCount { get; private set; }

        public static StubHandler Responding(HttpResponseMessage response) => new(() => response);

        public static StubHandler Throwing(Exception exception) => new(() => throw exception);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(_respond());
        }
    }
}
