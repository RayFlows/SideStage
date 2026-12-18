/*
 * 文件职责：检验公告和版本清单的签名、有效期、订阅范围以及服务不可用时的更新路径。
 * 隔离约定：本组用例使用临时 RSA 密钥和内存响应，既不联网，也不访问发行证书。
 */
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace SideStage.App.Tests;

[TestClass]
public sealed class SignedProjectFeedTests
{
    private static readonly ReleaseVersion Current = ReleaseVersion.Parse("0.3.0-beta.5")!;
    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static readonly RSA Signer = RSA.Create(2048);
    private static readonly string PublicKey = Convert.ToBase64String(Signer.ExportSubjectPublicKeyInfo());

    [ClassCleanup]
    public static void Cleanup() => Signer.Dispose();

    /// <summary>版本范围包含两端，正式版在同版本的所有测试版之后。</summary>
    [TestMethod]
    [DataRow(null, null, true)]
    [DataRow("0.3.0-beta.5", "0.3.0-beta.5", true)]
    [DataRow("0.3.0-beta.4", "0.3.0-beta.10", true)]
    [DataRow("0.3.0", null, false)]
    [DataRow(null, "0.3.0-beta.4", false)]
    [DataRow("无效", null, false)]
    public async Task FiltersNoticesLocally(string? minVersion, string? maxVersion, bool visible)
    {
        using var http = new HttpClient(new Handler(uri =>
        {
            Assert.AreEqual("https://sidetto.scumaker.com/v1/notices.json", uri.AbsoluteUri);
            return Signed("notices", [new { title = "维护", body = "第一行\n第二行", minVersion, maxVersion }]);
        }));
        var notice = await new SignedProjectFeed(http, PublicKey).ReadNoticeAsync(Current, default);
        Assert.AreEqual(visible, notice != null);
        if (!visible) return;
        Assert.AreEqual(Now, notice!.Published);
        Assert.AreEqual("第一行" + Environment.NewLine + "第二行", notice.Body);
    }

    /// <summary>签名覆盖类型和时间。没有内容长度的响应也要限制实际读取的字节数。</summary>
    [TestMethod]
    [DataRow("tampered")]
    [DataRow("kind")]
    [DataRow("future")]
    [DataRow("expired")]
    [DataRow("lifetime")]
    [DataRow("empty")]
    [DataRow("direction")]
    [DataRow("length")]
    [DataRow("chunked")]
    [DataRow("timeout")]
    [DataRow("json")]
    public async Task UnusableNoticeStaysSilent(string mode)
    {
        object[] messages = [new { title = "更新", body = mode == "direction" ? "\u202e正文" : "正文" }];
        using var http = new HttpClient(new Handler(_ => mode switch
        {
            "tampered" => Signed("notices", messages, tampered: true),
            "kind" => Signed("updates", messages),
            "future" => Signed("notices", messages, issued: Now + 300),
            "expired" => Signed("notices", messages, issued: Now - 300, expires: Now - 1),
            "lifetime" => Signed("notices", messages, expires: Now + 91 * 86400),
            "empty" => Signed("notices", []),
            "direction" => Signed("notices", messages),
            "length" => new ByteArrayContent(new byte[128 * 1024 + 1]),
            "chunked" => JsonContent.Create(new string('x', 128 * 1024)),
            "timeout" => throw new TaskCanceledException(),
            _ => new StringContent("{")
        }));
        Assert.IsNull(await new SignedProjectFeed(http, PublicKey).ReadNoticeAsync(Current, default));
    }

    /// <summary>核对两个固定下载地址、旧文件名与新文件名，已签名的候选无需再查询发行库。</summary>
    [TestMethod]
    [DataRow(false, "0.3.0", "SideStage")]
    [DataRow(true, "0.3.1-beta.1", "Sidetto")]
    public async Task UsesHighestSubscribedVersion(bool previews, string version, string product)
    {
        using var http = new HttpClient(new Handler(uri =>
        {
            Assert.AreEqual("https://sidetto.scumaker.com/v1/updates.json", uri.AbsoluteUri);
            return Signed("updates", [Release("0.3.1-beta.1", "Sidetto"), Release("0.3.0", "SideStage")]);
        }));
        var offer = await Feed(http).CheckAsync(default, previews);
        Assert.IsNotNull(offer);
        Assert.AreEqual($"{product}-{version}-Setup-x64.exe", offer.Installer);
        Assert.AreEqual($"https://github.com/RayFlows/Sidetto/releases/download/v{version}/",
            offer.Sources.Single(s => !s.Domestic).Assets.AbsoluteUri);
        Assert.AreEqual($"https://cnb.cool/fouramstage/SideStage/-/releases/download/v{version}/",
            offer.Sources.Single(s => s.Domestic).Assets.AbsoluteUri);
        var expectedHash = new string('a', 64);
        Assert.AreEqual(expectedHash, offer.ExpectedHash);
    }

    /// <summary>无清单、签名无效、下载位置不符合约定或清单里只有旧版本时，继续检查原来的两个来源。</summary>
    [TestMethod]
    [DataRow("empty")]
    [DataRow("old")]
    [DataRow("owner")]
    [DataRow("path")]
    [DataRow("file")]
    [DataRow("network")]
    [DataRow("tampered")]
    public async Task ChecksBothOriginalSourcesOnFallback(string mode)
    {
        List<string> hosts = [];
        using var http = new HttpClient(new Handler(uri =>
        {
            hosts.Add(uri.Host);
            if (uri.Host == "sidetto.scumaker.com")
            {
                if (mode == "network") throw new HttpRequestException();
                return Signed("updates", mode == "empty" ? [] : [Release(mode == "old" ? "0.2.1" : "0.3.1",
                    mode == "file" ? "Other" : "SideStage", mode == "owner" ? "Other/Sidetto" : "RayFlows/Sidetto",
                    mode == "path" ? "fouramstage/../other" : "fouramstage/SideStage")], tampered: mode == "tampered");
            }
            return JsonContent.Create(new[] { new { tag_name = "v0.3.0", draft = false, prerelease = false,
                assets = new[] { "SideStage-0.3.0-Setup-x64.exe", "SHA256SUMS.txt", "SHA256SUMS.sig" }
                    .Select(name => new { name, size = 42, state = "uploaded" }) } });
        }));
        Assert.AreEqual("0.3.0", (await Feed(http).CheckAsync(default))?.Version.Text);
        CollectionAssert.AreEquivalent(new[] { "sidetto.scumaker.com", "cnb.cool", "api.github.com" }, hosts);
    }

    /// <summary>窗口关闭时停止当前检查，即使取消和网络中断发生在同一刻也不再请求发行库。</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WindowCancellationStopsRequests(bool networkFailure)
    {
        using var stop = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(uri =>
        {
            Assert.AreEqual("sidetto.scumaker.com", uri.Host);
            stop.Cancel();
            if (networkFailure) throw new IOException();
            throw new TaskCanceledException();
        }));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Feed(http).CheckAsync(stop.Token));
    }

    private static ReleaseUpdateFeed Feed(HttpClient http) =>
        new(http, Current.Text, "RayFlows/SideStage", "fouramstage/SideStage", PublicKey) { ProjectFeed = new(http, PublicKey) };

    private static object Release(string version, string product, string github = "RayFlows/Sidetto",
        string cnb = "fouramstage/SideStage") => new { version, installer = $"{product}-{version}-Setup-x64.exe",
            size = 42, sha256 = new string('a', 64), notes = "更新说明", github, cnb };

    /// <summary>按发布脚本使用的字节格式签名，可在签名后改动一个字节。</summary>
    private static HttpContent Signed(string name, object[] items, long? issued = null, long? expires = null, bool tampered = false)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { kind = $"sidetto/v1/{name}",
            issued = issued ?? Now, expires = expires ?? Now + 3600, items });
        byte[] signature = Signer.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        if (tampered) signature[0] ^= 1;
        return JsonContent.Create(new { payload, signature });
    }

    private sealed class Handler(Func<Uri, HttpContent> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = reply(request.RequestUri!) });
        }
    }
}
