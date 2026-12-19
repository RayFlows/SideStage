/*
 * 文件职责：验证本地版本排序、测试渠道、发布包筛选、分页以及离线或接口失败时的行为。
 * 测试边界：请求只送往自定义内存处理器；测试不读取凭据、不调用浏览器，也不启动安装包。
 */
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sidetto.App;

namespace Sidetto.App.Tests;

[TestClass]
public sealed class ReleaseUpdateFeedTests
{
    /// <summary>品牌更名后仍能按标签下实际发布的文件名下载，两个来源都要匹配。</summary>
    [TestMethod]
    [DataRow("0.3.0-beta.2", "SideStage", "0.3.0")]
    [DataRow("0.3.0-beta.5", "SideStage", "0.3.0")]
    [DataRow("0.3.0", "SideStage", "0.3.1")]
    [DataRow("0.3.0", "Sidetto", "0.3.1")]
    [DataRow("0.3.1", "Sidetto", "0.3.2")]
    public async Task InstallerFollowsVerifiedOffer(string current, string product, string next)
    {
        string package = $"{product}-{next}-Setup-x64.exe";
        using HttpClient http = new(new Handler(_ => Json(new[] { Signed(next, package) })));
        var feed = new ReleaseUpdateFeed(http, current, "RayFlows/SideStage", "fouramstage/SideStage", "pinned");
        var offer = await feed.CheckAsync(default, false);
        Assert.IsNotNull(offer);
        Assert.AreEqual(2, offer.Sources.Count);
        Assert.AreEqual(package, offer.Installer);
    }

    /// <summary>两个发布源都能在原仓库发布更名后的安装包，正式版仍按订阅设置筛选测试渠道。</summary>
    [TestMethod]
    [DataRow(true, false, "0.3.0")]
    [DataRow(false, false, "0.3.0")]
    [DataRow(true, true, "0.4.0-beta.1")]
    [DataRow(false, true, "0.4.0-beta.1")]
    public async Task SignedInstallersFollowChannelAndExactName(bool domestic, bool previews, string expected)
    {
        using HttpClient http = new(new Handler(_ => Json(new[]
        {
            Signed("0.4.0-beta.1", "Sidetto-0.4.0-beta.1-Setup-x64.exe"),
            Signed("0.3.0", "Sidetto-0.3.0-Setup-x64.exe"),
            Signed("0.2.2", "SideStage-0.2.2-Setup-x64.exe")
        })));
        var feed = new ReleaseUpdateFeed(http, "0.2.2", domestic ? null : "RayFlows/SideStage",
            domestic ? "fouramstage/SideStage" : null, "pinned");
        var offer = await feed.CheckAsync(default, previews);
        Assert.AreEqual($"Sidetto-{expected}-Setup-x64.exe", offer?.Installer);
        StringAssert.Contains(offer!.Sources.Single().Assets.AbsolutePath, "/SideStage/");
    }

    /// <summary>最新安装包名称有歧义、版本不符或包含路径时，两边都有完整的旧版也要等最新版就绪。</summary>
    [TestMethod]
    [DataRow("Sidetto-0.8.0-Setup-x64.exe", "SideStage-0.8.0-Setup-x64.exe")]
    [DataRow("Sidetto-0.6.0-Setup-x64.exe", null)]
    [DataRow("Other-0.8.0-Setup-x64.exe", null)]
    [DataRow("../Sidetto-0.8.0-Setup-x64.exe", null)]
    public async Task RejectsAmbiguousInstallersOnBothSources(string name, string? second)
    {
        List<string> hosts = [];
        using HttpClient http = new(new Handler(request =>
        {
            hosts.Add(request.RequestUri!.Host);
            return Json(new[]
            {
                Signed("0.8.0", second == null ? [name] : [name, second]),
                Signed("0.3.0", "Sidetto-0.3.0-Setup-x64.exe")
            });
        }));
        var offer = await new ReleaseUpdateFeed(http, "0.2.2", "RayFlows/SideStage", "fouramstage/SideStage", "pinned")
            .CheckAsync(default);
        CollectionAssert.AreEqual(new[] { "cnb.cool", "api.github.com" }, hosts);
        Assert.IsNull(offer);
    }

    /// <summary>旧地址仍有兼容版或发生重定向时，两个来源分别读取固定新地址并合并相同的安装包。</summary>
    [TestMethod]
    [DataRow(true, 200)]
    [DataRow(true, 404)]
    [DataRow(false, 301)]
    [DataRow(false, 200)]
    public async Task OfficialMigrationUsesFixedRepositories(bool domestic, int status)
    {
        using HttpClient http = new(new Handler(request =>
        {
            var uri = request.RequestUri!;
            bool mirror = uri.Host == "cnb.cool";
            if (uri.AbsolutePath.Contains("/SideStage/"))
                return mirror != domestic || status == 200 ? Json(new[] { Signed("0.2.2", "SideStage-0.2.2-Setup-x64.exe") })
                    : new((HttpStatusCode)status) { Headers = { Location = new("https://untrusted.invalid/") } };
            Assert.AreEqual(mirror ? "/fouramstage/Sidetto/-/releases" : "/repos/RayFlows/Sidetto/releases", uri.AbsolutePath);
            return Json(new[] { Signed("0.3.0", "Sidetto-0.3.0-Setup-x64.exe") });
        }));
        var offer = await new ReleaseUpdateFeed(http, "0.2.2", "RayFlows/SideStage", "fouramstage/SideStage", "pinned")
            .CheckAsync(default);
        Assert.IsNotNull(offer);
        Assert.AreEqual("Sidetto-0.3.0-Setup-x64.exe", offer.Installer);
        Assert.AreEqual(2, offer.Sources.Count);
        Assert.AreEqual("https://cnb.cool/fouramstage/Sidetto/-/releases/download/v0.3.0/",
            offer.Sources.Single(s => s.Domestic).Assets.AbsoluteUri);
        Assert.AreEqual("https://github.com/RayFlows/Sidetto/releases/download/v0.3.0/",
            offer.Sources.Single(s => !s.Domestic).Assets.AbsoluteUri);
    }

    /// <summary>两边分别迁移时，保留仍在使用的原地址。未发布正式版的空列表也能继续查新地址。</summary>
    [TestMethod]
    [DataRow(true, 301)]
    [DataRow(true, 302)]
    [DataRow(true, 307)]
    [DataRow(true, 308)]
    [DataRow(true, 404)]
    [DataRow(true, 200)]
    [DataRow(false, 301)]
    [DataRow(false, 404)]
    [DataRow(false, 200)]
    public async Task MovingOneRepositoryKeepsTheOtherDownloadPath(bool moveMirror, int status)
    {
        using HttpClient http = new(new Handler(request =>
        {
            var uri = request.RequestUri!;
            bool moving = (uri.Host == "cnb.cool") == moveMirror;
            bool legacy = uri.AbsolutePath.Contains("/SideStage/");
            if (moving && legacy)
                return status == 200 ? Json(Array.Empty<object>()) :
                    new((HttpStatusCode)status) { Headers = { Location = new("https://untrusted.invalid/") } };
            Assert.AreNotEqual(moving, legacy);
            return Json(new[] { Signed("0.3.0", "SideStage-0.3.0-Setup-x64.exe") });
        }));
        var offer = await new ReleaseUpdateFeed(http, "0.3.0-beta.6", "RayFlows/SideStage", "fouramstage/SideStage", "pinned")
            .CheckAsync(default, false);
        Assert.IsNotNull(offer);
        var cnb = moveMirror ? "Sidetto" : "SideStage";
        var github = moveMirror ? "SideStage" : "Sidetto";
        Assert.AreEqual($"https://cnb.cool/fouramstage/{cnb}/-/releases/download/v0.3.0/",
            offer.Sources.Single(s => s.Domestic).Assets.AbsoluteUri);
        Assert.AreEqual($"https://github.com/RayFlows/{github}/releases/download/v0.3.0/",
            offer.Sources.Single(s => !s.Domestic).Assets.AbsoluteUri);
        Assert.AreEqual("SideStage-0.3.0-Setup-x64.exe", offer.Installer);
    }

    /// <summary>新地址启用前，旧版能收到兼容版。已安装兼容版与高版本测试渠道的用户都不会收到降级提示。</summary>
    [TestMethod]
    [DataRow("0.2.1", "SideStage-0.2.2-Setup-x64.exe")]
    [DataRow("0.2.2", null)]
    [DataRow("0.3.0-beta.2", null)]
    public async Task BridgeAvailableBeforeRename(string current, string? expected)
    {
        using HttpClient http = new(new Handler(request => request.RequestUri!.AbsolutePath.Contains("/Sidetto/")
            ? new(HttpStatusCode.NotFound) : Json(new[] { Signed("0.2.2", "SideStage-0.2.2-Setup-x64.exe") })));
        var offer = await new ReleaseUpdateFeed(http, current, "RayFlows/SideStage", "fouramstage/SideStage", "pinned")
            .CheckAsync(default, false);
        Assert.AreEqual(expected, offer?.Installer);
    }

    /// <summary>同时提供两种来源各自的完成标记，校验签名附件和安装包的配对。</summary>
    private static object Signed(string version, params string[] installers) =>
        new { tag_name = "v" + version, draft = false, prerelease = version.Contains('-'),
            assets = installers.Append("SHA256SUMS.txt").Append("SHA256SUMS.sig")
                .Select(name => new { name, state = "uploaded", size = 42L }).ToArray() };

    /// <summary>即使测试版排序靠前、标签错误或没有可下载的资产，正式版也只看正式的 x64 包。</summary>
    [TestMethod]
    public async Task StableOnlyOffersPublishedStableInstaller()
    {
        var entries = new[] { Entry("v2.0.0-beta.3"), Entry("v1.5.0", prerelease: true), Entry("1.6.0", draft: true),
            Entry("1.8.0", asset: "Source.zip"), Entry("1.9.0", state: "open"), Entry("v1.1.0"), Entry("v../../invalid") };
        using HttpClient http = new(new Handler(_ => Json(entries)));
        var offer = await new ReleaseUpdateFeed(http, "1.0.0", "example/SideStage").CheckAsync(default);
        Assert.AreEqual("https://github.com/example/SideStage/releases/tag/v1.1.0", offer?.Page.AbsoluteUri);
    }

    /// <summary>两个发布源按显式订阅筛选。正式版可以试用测试包，取消订阅的测试版只向更高正式版升级。</summary>
    [TestMethod]
    [DataRow("1.0.0", true, "1.2.0-beta.1")]
    [DataRow("1.0.0-beta.1", false, "1.1.0")]
    [DataRow("1.2.0-beta.1", false, null)]
    public async Task SubscriptionOverridesInstalledChannel(string current, bool subscribe, string? expected)
    {
        foreach (bool domestic in new[] { false, true })
        {
            using HttpClient http = new(new Handler(_ => domestic
                ? Json(new[] { MirrorEntry("1.2.0-beta.1", prerelease: true), MirrorEntry("1.1.0") })
                : Json(new[] { Entry("v1.2.0-beta.1", prerelease: true), Entry("v1.1.0") })));
            var feed = new ReleaseUpdateFeed(http, current, domestic ? null : "a/b", domestic ? "c/d" : null);
            Assert.AreEqual(expected, (await feed.CheckAsync(default, subscribe))?.Version.Text);
        }
    }

    /// <summary>第一页填满时继续请求后续页；测试渠道按数字序号比较，且可升级到同主版本正式版。</summary>
    [TestMethod]
    public async Task BetaPaginatesAndCanGraduateToStable()
    {
        int requests = 0;
        using HttpClient http = new(new Handler(request =>
        {
            requests++;
            Assert.AreEqual($"https://api.github.com/repos/example/SideStage/releases?per_page=50&page={requests}", request.RequestUri!.AbsoluteUri);
            return requests == 1 ? Json(Enumerable.Repeat(Entry("0.1.0-beta.10", prerelease: true), 50))
                                  : Json(new[] { Entry("v0.1.0"), Entry("0.1.0-rc.1") });
        }));
        Assert.IsGreaterThan(0, ReleaseVersion.Parse("0.1.0-beta.10")!.CompareTo(ReleaseVersion.Parse("0.1.0-beta.2")));
        var offer = await new ReleaseUpdateFeed(http, "0.1.0-beta.2", "example/SideStage").CheckAsync(default);
        Assert.AreEqual(2, requests);
        Assert.AreEqual("0.1.0", offer?.Version.Text);
    }

    /// <summary>同一版本或较旧版本不重复提示。</summary>
    [TestMethod]
    public async Task EqualOrOlderHasNoOffer()
    {
        using HttpClient http = new(new Handler(_ => Json(new[] { Entry("v1.0.0"), Entry("v1.0.0-beta.9") })));
        Assert.IsNull(await new ReleaseUpdateFeed(http, "1.0.0", "example/SideStage").CheckAsync(default));
    }

    /// <summary>缺少仓库、外部网址及不受支持的本地版本都不会向网络发送请求。</summary>
    [TestMethod]
    [DataRow("1.0.0", null)]
    [DataRow("1.0.0", "https://example.org/download")]
    [DataRow("1.0.0", "example/..")]
    [DataRow("development", "example/SideStage")]
    public async Task UnconfiguredNeverSends(string version, string? repo)
    {
        using HttpClient http = new(new Handler(_ => throw new AssertFailedException("不应发起请求。")));
        var feed = new ReleaseUpdateFeed(http, version, repo);
        Assert.IsFalse(feed.IsConfigured);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => feed.CheckAsync(default));
    }

    /// <summary>限流不能返回「没有更新」，取消请求必须能离开等待。</summary>
    [TestMethod]
    public async Task FailureAndCancellationDoNotBecomeUpToDate()
    {
        using HttpClient http = new(new Handler(_ => new(HttpStatusCode.TooManyRequests)));
        var feed = new ReleaseUpdateFeed(http, "1.0.0", "example/SideStage");
        await Assert.ThrowsAsync<HttpRequestException>(() => feed.CheckAsync(default));
        await Assert.ThrowsAsync<OperationCanceledException>(() => feed.CheckAsync(new CancellationToken(true)));
    }

    /// <summary>GitHub 限流时即使 CNB 匿名查询成功也无法确认同步状态，提示稍后再查。</summary>
    [TestMethod]
    public async Task GitHubFailurePreventsMirrorOnlyOffer()
    {
        using HttpClient http = new(new Handler(request =>
        {
            if (request.RequestUri!.Host == "api.github.com") return new(HttpStatusCode.TooManyRequests);
            Assert.AreEqual("https://cnb.cool/example/sub/SideStage/-/releases?page_size=50&page=1", request.RequestUri.AbsoluteUri);
            Assert.AreEqual("application/json", request.Headers.Accept.Single().MediaType);
            Assert.IsNull(request.Headers.Authorization);
            return Json(new[] { MirrorEntry("1.1.0") });
        }));
        var feed = new ReleaseUpdateFeed(http, "1.0.0", "example/SideStage", "example/sub/SideStage");
        await Assert.ThrowsAsync<HttpRequestException>(() => feed.CheckAsync(default));
    }

    /// <summary>任一来源领先时，既不提示领先的版本，也不推荐两个来源都有的上一版。</summary>
    [TestMethod]
    [DataRow("0.3.0-beta.3", "0.3.0-beta.4", true, false)]
    [DataRow("0.3.0-beta.3", "0.3.0-beta.4", true, true)]
    [DataRow("0.3.0", "0.3.1", false, false)]
    [DataRow("0.3.0", "0.3.1", false, true)]
    public async Task WaitsForBothLatestReleases(string previous, string latest, bool previews, bool mirrorAhead)
    {
        bool synced = false;
        object old = Signed(previous, $"SideStage-{previous}-Setup-x64.exe");
        object next = Signed(latest, $"SideStage-{latest}-Setup-x64.exe");
        using HttpClient http = new(new Handler(request =>
            synced || (request.RequestUri!.Host == "cnb.cool") == mirrorAhead
                ? Json(new[] { old, next }) : Json(new[] { old })));
        var feed = new ReleaseUpdateFeed(http, "0.2.2", "a/b", "c/d", "pinned");
        Assert.IsNull(await feed.CheckAsync(default, previews));
        synced = true;
        var offer = await feed.CheckAsync(default, previews);
        Assert.IsNotNull(offer);
        Assert.AreEqual(latest, offer.Version.Text);
        Assert.AreEqual(2, offer.Sources.Count);
    }

    /// <summary>只订阅正式版时，测试版的同步进度不影响两个来源已有的正式版。</summary>
    [TestMethod]
    public async Task UnsyncedBetaOnlyHoldsBackSubscribers()
    {
        object stable = Signed("1.1.0", "SideStage-1.1.0-Setup-x64.exe");
        using HttpClient http = new(new Handler(request => request.RequestUri!.Host == "cnb.cool"
            ? Json(new[] { stable, MirrorEntry("1.2.0-beta.1", draft: true, prerelease: true) })
            : Json(new[] { Signed("1.2.0-beta.1", "SideStage-1.2.0-beta.1-Setup-x64.exe"), stable })));
        var feed = new ReleaseUpdateFeed(http, "1.0.0", "a/b", "c/d", "pinned");
        Assert.IsNull(await feed.CheckAsync(default, true));
        Assert.AreEqual("1.1.0", (await feed.CheckAsync(default, false))?.Version.Text);
    }

    /// <summary>两个仓库可以使用不同的标签前缀和说明。发布渠道或安装包信息冲突时等待同步。</summary>
    [TestMethod]
    [DataRow("same")]
    [DataRow("hash")]
    [DataRow("size")]
    [DataRow("brand")]
    [DataRow("empty")]
    [DataRow("channel")]
    public async Task MatchesIndependentDownloadSources(string mode)
    {
        string expected = new string('b', 64);
        using HttpClient http = new(new Handler(request =>
        {
            bool mirror = request.RequestUri!.Host == "cnb.cool";
            string brand = mirror && mode == "brand" ? "Sidetto" : "SideStage";
            return Json(new[] { new { tag_name = mirror ? "1.1.0" : "v1.1.0", draft = false, prerelease = mirror && mode == "channel",
                body = mirror ? "旧说明" : "新说明",
                assets = new[] { $"{brand}-1.1.0-Setup-x64.exe", "SHA256SUMS.txt", "SHA256SUMS.sig" }
                    .Select(name => new { name, state = "uploaded", hash_algo = "sha256",
                        hash_value = mode == "hash" ? new string('c', 64) : expected.ToUpperInvariant(),
                        digest = $"sha256:{expected}", size = mirror ? mode switch { "size" => 30, "empty" => 0, _ => 42 } : 42 })
            } });
        }));
        var offer = await new ReleaseUpdateFeed(http, "1.0.0", "a/b", "c/d", "pinned").CheckAsync(default, true);
        if (mode != "same")
        {
            Assert.IsNull(offer);
            return;
        }
        Assert.IsNotNull(offer);
        Assert.AreEqual("新说明", offer.Notes);
        Assert.AreEqual(expected, offer.ExpectedHash);
        Assert.AreEqual(2, offer.Sources.Count);
        Assert.AreEqual("https://github.com/a/b/releases/download/v1.1.0/", offer.Sources.Last().Assets.AbsoluteUri);
        Assert.AreEqual("https://cnb.cool/c/d/-/releases/download/1.1.0/", offer.Sources.First().Assets.AbsoluteUri);
    }

    /// <summary>镜像请求失败时提示重试；成功读取后发现镜像仍在同步时按暂无更新处理。</summary>
    [TestMethod]
    [DataRow("rate")]
    [DataRow("timeout")]
    [DataRow("html")]
    [DataRow("empty")]
    [DataRow("old")]
    [DataRow("partial")]
    [DataRow("checksum")]
    public async Task UnusableMirrorPreventsGitHubOnlyOffer(string failure)
    {
        List<string> hosts = [];
        using HttpClient http = new(new Handler(request =>
        {
            hosts.Add(request.RequestUri!.Host);
            if (request.RequestUri.Host == "api.github.com") return Json(new[] { Entry("v1.2.0") });
            return failure switch
            {
                "rate" => new(HttpStatusCode.TooManyRequests),
                "timeout" => throw new TaskCanceledException(),
                "html" => new(HttpStatusCode.OK) { Content = new StringContent("<html>登录</html>") },
                "empty" => Json(Array.Empty<object>()),
                "old" => Json(new[] { MirrorEntry("0.9.0") }),
                "partial" => Json(new[] { MirrorEntry("1.0.0"), MirrorEntry("1.2.0", size: 0) }),
                _ => Json(new[] { MirrorEntry("1.2.0", checksum: false) }),
            };
        }));
        var feed = new ReleaseUpdateFeed(http, "1.0.0", "origin/SideStage", "mirror/SideStage");
        switch (failure)
        {
            case "rate": await Assert.ThrowsAsync<HttpRequestException>(() => feed.CheckAsync(default)); break;
            case "timeout": await Assert.ThrowsAsync<OperationCanceledException>(() => feed.CheckAsync(default)); break;
            case "html": await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => feed.CheckAsync(default)); break;
            default: Assert.IsNull(await feed.CheckAsync(default)); break;
        }
        CollectionAssert.AreEqual(new[] { "cnb.cool", "api.github.com" }, hosts);
    }

    /// <summary>国内源同样翻页；正式用户不会收到渠道字段为 true 或标签自带 beta 后缀的测试包。</summary>
    [TestMethod]
    public async Task MirrorPaginatesAndFiltersStable()
    {
        int page = 0;
        using HttpClient http = new(new Handler(request =>
        {
            Assert.AreEqual($"?page_size=50&page={++page}", request.RequestUri!.Query);
            return page == 1 ? Json(Enumerable.Repeat(MirrorEntry("2.0.0", prerelease: true), 50))
                : Json(new[] { MirrorEntry("3.0.0-beta.4"), MirrorEntry("1.1.0") });
        }));
        var offer = await new ReleaseUpdateFeed(http, "1.0.0", null, "mirror/SideStage").CheckAsync(default);
        Assert.AreEqual("1.1.0", offer?.Version.Text);
        Assert.AreEqual(2, page);
    }

    /// <summary>取消来自窗口而不是镜像时，不再访问备用源；两边都限流则向界面报告失败。</summary>
    [TestMethod]
    public async Task ExplicitCancelAndDoubleFailurePropagate()
    {
        using var stop = new CancellationTokenSource();
        using HttpClient cancel = new(new Handler(request =>
        {
            Assert.AreEqual("cnb.cool", request.RequestUri!.Host);
            stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
            return Json(Array.Empty<object>());
        }));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new ReleaseUpdateFeed(cancel, "1.0.0", "a/b", "c/d").CheckAsync(stop.Token));
        int requests = 0;
        using HttpClient failed = new(new Handler(_ => { requests++; return new(HttpStatusCode.Forbidden); }));
        await Assert.ThrowsAsync<HttpRequestException>(() => new ReleaseUpdateFeed(failed, "1.0.0", "a/b", "c/d").CheckAsync(default));
        Assert.AreEqual(2, requests);
    }

    /// <summary>国内路径必须是固定组织下的仓库名。拒绝绝对 URL、路径穿越、查询串和无版本的开发包。</summary>
    [TestMethod]
    [DataRow("1.0.0", "https://cnb.cool/a/b")]
    [DataRow("1.0.0", "a/../b")]
    [DataRow("1.0.0", "a/b?redirect=x")]
    [DataRow("development", "a/b")]
    public void InvalidMirrorIsNotConfigured(string version, string repo)
    {
        using HttpClient http = new(new Handler(_ => throw new AssertFailedException("不应发起请求。")));
        Assert.IsFalse(new ReleaseUpdateFeed(http, version, null, repo).IsConfigured);
    }

    /// <summary>最新版本的签名附件缺失时，无论缺在哪边、列表顺序如何，都不能退回旧的已签名版本。</summary>
    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task MissingSignaturePreventsFallbackToOlderRelease(bool missingMirror, bool missingOrigin)
    {
        var previous = Signed("1.1.0", "SideStage-1.1.0-Setup-x64.exe");
        var latest = Signed("1.2.0", "SideStage-1.2.0-Setup-x64.exe");
        var incomplete = new { tag_name = "v1.2.0", draft = false, prerelease = false,
            assets = new[] { "SideStage-1.2.0-Setup-x64.exe", "SHA256SUMS.txt" }
                .Select(name => new { name, state = "uploaded", size = 42L }).ToArray() };
        using HttpClient http = new(new Handler(request => request.RequestUri!.Host == "cnb.cool"
            ? Json(new[] { previous, missingMirror ? incomplete : latest })
            : Json(new[] { missingOrigin ? incomplete : latest, previous })));
        var offer = await new ReleaseUpdateFeed(http, "1.0.0", "org/app", "mirror/app", "pinned").CheckAsync(default);
        Assert.IsNull(offer);
    }

    /// <summary>构造 CNB 已关联的附件列表；允许模拟空文件、漏传摘要、草稿和预发布。</summary>
    private static object MirrorEntry(string version, long size = 42, bool checksum = true, bool draft = false, bool prerelease = false) =>
        new { tag_name = $"v{version}", draft, prerelease, assets = new[] {
            new { name = $"SideStage-{version}-Setup-x64.exe", size },
            new { name = checksum ? "SHA256SUMS.txt" : "other.txt", size = 96L } } };

    /// <summary>生成一个类似发布 API 的条目，并故意附带不可信的外部链接以验证程序不会打开它。</summary>
    private static object Entry(string tag, bool draft = false, bool prerelease = false, string? asset = null, string state = "uploaded") =>
        new { tag_name = tag, draft, prerelease, html_url = "https://example.invalid/not-the-release",
            assets = new[] { new { state, name = asset ?? $"SideStage-{tag.TrimStart('v')}-Setup-x64.exe" } } };

    /// <summary>使用结构化序列化构造 HTTP 响应。</summary>
    private static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        /// <summary>仅在内存中响应请求，并模拟正常的取消语义。</summary>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(reply(request));
        }
    }
}
