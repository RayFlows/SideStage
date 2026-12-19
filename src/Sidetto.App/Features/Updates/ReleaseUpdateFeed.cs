/*
 * 文件职责：并行读取构建时指定的发行库，两个来源都备齐订阅渠道的同一最新版后才提示更新。
 * 信任边界：不读取用户凭据，不发送本机标识，不下载或运行程序；发布页由固定仓库和已验证的标签构造。
 * 发行约定：三段数字版本，可附 alpha.N、beta.N 或 rc.N。发布标签可带小写 v 前缀。
 */
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sidetto.App;

/// <summary>比较项目采用的发行版本；同一主版本内按 alpha、beta、rc、正式版及数字序号排序。</summary>
internal sealed record ReleaseVersion(Version Core, int Channel, int Serial, string Text) : IComparable<ReleaseVersion>
{
    /// <summary>解析仓库允许的版本格式；过大的数字、非标准标签和未知渠道不作为安装候选。</summary>
    internal static ReleaseVersion? Parse(string? value)
    {
        if (value is not { Length: > 0 and <= 64 }) return null;
        Match m = Regex.Match(value, @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-(alpha|beta|rc)\.(0|[1-9][0-9]*))?\z");
        if (!m.Success || !Version.TryParse(value.Split('-')[0], out Version? core) ||
            Math.Max(core.Major, Math.Max(core.Minor, core.Build)) > ushort.MaxValue) return null;
        int channel = m.Groups[4].Value switch { "alpha" => 0, "beta" => 1, "rc" => 2, _ => 3 };
        int serial = 0;
        if (channel != 3 && !int.TryParse(m.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out serial)) return null;
        return new(core, channel, serial, value);
    }

    /// <summary>按数字而不是字符串比较，以便 beta.10 正确排在 beta.2 之后。</summary>
    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null) return 1;
        int result = Core.CompareTo(other.Core);
        if (result == 0) result = Channel.CompareTo(other.Channel);
        return result != 0 ? result : Serial.CompareTo(other.Serial);
    }
}

/// <summary>同一标签的公开来源。根路径完全由构建仓库与校验过的标签组成，不采用发布说明内的链接。</summary>
internal sealed record UpdateSource(bool Domestic, Uri Assets);

/// <summary>界面展示的版本、纯文本说明与可选下载源；所有候选必须提供同一版本的签名安装包。</summary>
internal sealed record ReleaseOffer(ReleaseVersion Version, Uri Page, string Notes, IReadOnlyList<UpdateSource> Sources,
    string? ExpectedHash = null, bool UsesSidettoFileName = false, long? InstallerSize = null)
{
    // 下载时按真实附件名验签。旧更新器按本地文件名判断重启入口，两个名字可以分开迁移。
    internal string? AssetName { get; init; }
    internal string Installer => AssetName ?? CacheInstaller;
    internal string CacheInstaller => InstallerName(Version, UsesSidettoFileName);

    /// <summary>只用已解析的版本和两个固定名称组成文件名，供列表筛选、清单核对和下载共用。</summary>
    internal static string InstallerName(ReleaseVersion version, bool sidetto) =>
        $"{(sidetto ? "Sidetto" : "SideStage")}-{version.Text}-Setup-x64.exe";
}

/// <summary>仅桌面应用使用的更新源；离线试装版没有仓库配置，永远不发请求。</summary>
internal sealed class ReleaseUpdateFeed
{
    private static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
        { MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    private readonly HttpClient _client;
    private readonly string? _github;
    private readonly string? _cnb;
    internal string? SigningKey { get; }
    internal SignedProjectFeed? ProjectFeed { get; init; }
    internal ReleaseVersion Current { get; }
    internal bool IsConfigured => _github != null || _cnb != null;
    private bool HasBothSources => _github != null && _cnb != null;

    /// <summary>从应用自身的程序集读取版本和发布时写入的仓库；不信任工作目录、环境变量或用户粘贴的网址。</summary>
    internal static ReleaseUpdateFeed FromBuild()
    {
        Assembly assembly = typeof(ReleaseUpdateFeed).Assembly;
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        string? github = metadata.FirstOrDefault(a => a.Key == "Sidetto.UpdateRepository")?.Value;
        string? cnb = metadata.FirstOrDefault(a => a.Key == "Sidetto.CnbRepository")?.Value;
        string? key = metadata.FirstOrDefault(a => a.Key == "Sidetto.UpdatePublicKey")?.Value;
        bool official = github is "RayFlows/SideStage" or "RayFlows/Sidetto" &&
            cnb is "fouramstage/SideStage" or "fouramstage/Sidetto";
        return new(Client, version, github, cnb, key)
        {
            ProjectFeed = official && !string.IsNullOrEmpty(key) && ReleaseVersion.Parse(version) != null
                ? new(Client, key) { CacheKey = StartupElevation.SettingsKey } : null
        };
    }

    /// <summary>绑定版本、固定仓库和 HTTP 客户端。测试可替换传输层，不需要联网。</summary>
    internal ReleaseUpdateFeed(HttpClient client, string version, string? github, string? cnb = null, string? signingKey = null)
    {
        _client = client;
        SigningKey = signingKey;
        var parsed = ReleaseVersion.Parse(version);
        Current = parsed ?? new ReleaseVersion(new Version(0, 0, 0), 0, 0, "开发版");
        if (parsed == null) return;
        _github = github != null && Regex.IsMatch(github, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\z") ? github : null;
        _cnb = cnb is { Length: <= 255 } && Regex.IsMatch(cnb, @"\A(?:[A-Za-z0-9][A-Za-z0-9_.-]*/)+[A-Za-z0-9][A-Za-z0-9_.-]*\z") ? cnb : null;
    }

    /// <summary>两个来源同步前按暂无更新处理。请求失败时让界面提示重试，单源构建只检查配置的仓库。</summary>
    internal async Task<ReleaseOffer?> CheckAsync(CancellationToken cancellation, bool? includePrereleases = null)
    {
        if (!IsConfigured) throw new InvalidOperationException("此版本未配置公开发布仓库。");
        bool previews = includePrereleases ?? Current.Channel != 3;
        UpdateCompatibility? policy = null;
        if (ProjectFeed != null)
        {
            var rules = ProjectFeed.ReadCompatibilityAsync(Current, previews, cancellation);
            var updates = ProjectFeed.ReadUpdateAsync(Current, previews, cancellation);
            await Task.WhenAll(rules, updates).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            policy = await rules.ConfigureAwait(false);
            if (policy.Paused) return null;
            if (policy.Next != null) return policy.Next;
            if (await updates.ConfigureAwait(false) is { } offer && policy.Allows(offer)) return offer;
        }
        var results = await Task.WhenAll(ReadSourceAsync(_cnb, true, previews, cancellation),
            ReadSourceAsync(_github, false, previews, cancellation)).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        var latest = HasBothSources ? SelectRelease(results[0], results[1]) : (results[0] ?? results[1])?.Offer;
        return latest?.Version.CompareTo(Current) > 0 && policy?.Allows(latest) != false ? latest : null;
    }

    /// <summary>检查后用户可能隔几天才点下载或安装。两个入口都在操作前复查暂停和过渡版本。</summary>
    internal async Task<bool> CanProceedAsync(ReleaseOffer offer, bool previews, CancellationToken token)
    {
        if (ProjectFeed == null) return true;
        var policy = await ProjectFeed.ReadCompatibilityAsync(Current, previews, token).ConfigureAwait(false);
        return policy.Allows(offer);
    }

    /// <summary>为每个来源单独计时。旧仓库和更名后的仓库共用时限，用户取消时立即结束整次检查。</summary>
    private async Task<PublishedRelease?> ReadSourceAsync(string? repo, bool cnb,
        bool previews, CancellationToken cancellation)
    {
        if (repo == null) return null;
        cancellation.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(cnb ? 6 : 15));
        return await ReadLatestAsync(repo, cnb, previews, timeout.Token).ConfigureAwait(false);
    }

    /// <summary>核对两个来源的版本、发布渠道和安装包。同步完成后保留各自的下载地址，发行说明优先用 GitHub 的。</summary>
    private static ReleaseOffer? SelectRelease(PublishedRelease? mirror, PublishedRelease? origin)
    {
        if (mirror?.Offer is not { } cnb || origin?.Offer is not { } github ||
            mirror.Prerelease != origin.Prerelease || cnb.Version != github.Version ||
            cnb.Installer != github.Installer || cnb.InstallerSize != github.InstallerSize ||
            (cnb.ExpectedHash != null && github.ExpectedHash != null &&
             !string.Equals(cnb.ExpectedHash, github.ExpectedHash, StringComparison.OrdinalIgnoreCase))) return null;
        return github with
        {
            Notes = github.Notes.Length > 0 ? github.Notes : cnb.Notes,
            ExpectedHash = github.ExpectedHash ?? cnb.ExpectedHash,
            Sources = [.. cnb.Sources, .. github.Sources]
        };
    }

    /// <summary>只有官方构建会检查同一发布者名下的新地址。派生仓库继续使用构建时指定的地址。</summary>
    private static string? RenamedRepository(string? repo, bool cnb) => (repo, cnb) switch
    {
        ("fouramstage/SideStage", true) => "fouramstage/Sidetto",
        ("RayFlows/SideStage", false) => "RayFlows/Sidetto",
        _ => null
    };

    /// <summary>旧地址仍可保留兼容版。已装兼容版或旧地址发生迁移时，再查固定的新地址，忽略响应中的跳转目标。</summary>
    private async Task<PublishedRelease?> ReadLatestAsync(string repo, bool cnb, bool includePrereleases, CancellationToken cancellation)
    {
        string? renamed = RenamedRepository(repo, cnb);
        PublishedRelease? current;
        try
        {
            current = await ReadRepositoryAsync(repo, cnb, includePrereleases, cancellation).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (renamed != null && (int?)ex.StatusCode is 301 or 302 or 307 or 308 or 404)
        {
            return await ReadRepositoryAsync(renamed, cnb, includePrereleases, cancellation).ConfigureAwait(false);
        }
        if (renamed == null || current?.Version.CompareTo(Current) > 0) return current;
        try
        {
            var next = await ReadRepositoryAsync(renamed, cnb, includePrereleases, cancellation).ConfigureAwait(false);
            return next?.Version.CompareTo(current?.Version) > 0 ? next : current;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // 新仓库尚未启用时，沿用已成功读取的 SideStage 列表。
            return current;
        }
    }

    /// <summary>公开版本和附件可能分批到达。保留版本号，避免两个来源同时缺附件时退回上一版。</summary>
    private sealed record PublishedRelease(ReleaseVersion Version, bool Prerelease, ReleaseOffer? Offer);

    /// <summary>分页读取一个固定来源。双源构建以订阅渠道的最新公开版本为准，单源构建沿用最高可用版本。</summary>
    private async Task<PublishedRelease?> ReadRepositoryAsync(string repo, bool cnb, bool includePrereleases, CancellationToken cancellation)
    {
        PublishedRelease? best = null;
        const int pageSize = 50;
        for (int page = 1; page <= 20; page++)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, cnb
                ? $"https://cnb.cool/{repo}/-/releases?page_size={pageSize}&page={page}"
                : $"https://api.github.com/repos/{repo}/releases?per_page={pageSize}&page={page}");
            request.Headers.UserAgent.ParseAdd("Sidetto-UpdateCheck");
            // CNB 公共站点在同一路径上按 Accept 区分 HTML 和匿名 JSON；客户端无需携带写入令牌。
            request.Headers.Accept.ParseAdd(cnb ? "application/json" : "application/vnd.github+json");
            using HttpResponseMessage response = await _client.SendAsync(request, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var entries = await response.Content.ReadFromJsonAsync<Entry?[]>(cancellation).ConfigureAwait(false)
                ?? throw new JsonException("发布列表为空响应。");
            foreach (var entry in entries)
            {
                if (entry?.Tag is not { Length: > 0 } tag || entry.Draft != false || entry.Prerelease is null) continue;
                ReleaseVersion? version = ReleaseVersion.Parse(tag.StartsWith('v') ? tag[1..] : tag);
                if (version is null || version.CompareTo(best?.Version) <= 0) continue;
                if (!includePrereleases && (entry.Prerelease.Value || version.Channel != 3)) continue;
                var offer = ReadOffer(entry, version, tag, repo, cnb);
                if (HasBothSources || offer != null) best = new(version, entry.Prerelease.Value, offer);
            }
            if (entries.Length < pageSize) return best;
        }
        throw new InvalidDataException("发布列表过长，未能完整检查。");
    }

    /// <summary>检查当前版本的安装包、摘要和签名附件是否已就绪。下载时再核验签名和文件内容。</summary>
    private ReleaseOffer? ReadOffer(Entry entry, ReleaseVersion version, string tag, string repo, bool cnb)
    {
        if (entry.Assets == null) return null;
        string legacy = ReleaseOffer.InstallerName(version, false);
        string sidetto = ReleaseOffer.InstallerName(version, true);
        // 每份签名清单只绑定一个安装包。两个名字同时出现时，等待发布者明确本次发行的文件。
        var installers = entry.Assets.Where(a => a != null && (a.Name == legacy || a.Name == sidetto)
            && a.IsAvailable(cnb)).Take(2).ToArray();
        if (installers is not [{ } asset]) return null;
        bool signed = !string.IsNullOrEmpty(SigningKey);
        if ((cnb || signed) && !entry.Assets.Any(a => a?.Name == "SHA256SUMS.txt" && a.IsAvailable(cnb))) return null;
        if (signed && !entry.Assets.Any(a => a?.Name == "SHA256SUMS.sig" && a.IsAvailable(cnb))) return null;
        string pages = cnb ? $"https://cnb.cool/{repo}/-/releases" : $"https://github.com/{repo}/releases";
        var source = new UpdateSource(cnb, new($"{pages}/download/{tag}/"));
        string notes = entry.Body?.Trim() ?? "";
        string? hash = cnb ? (asset.HashAlgo == "sha256" ? asset.HashValue : null) :
            (asset.Digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? asset.Digest[7..] : null);
        return new(version, new Uri($"{pages}/tag/{tag}"), notes.Length > 16000 ? notes[..16000] : notes,
            [source], hash, asset.Name == sidetto, asset.Size);
    }

    private sealed record Entry([property: JsonPropertyName("tag_name")] string? Tag, bool? Draft, bool? Prerelease, Asset?[]? Assets, string? Body);
    private sealed record Asset(string? Name, string? State, long? Size, string? Digest,
        [property: JsonPropertyName("hash_algo")] string? HashAlgo, [property: JsonPropertyName("hash_value")] string? HashValue)
    {
        /// <summary>CNB 以绑定后的大小为准，GitHub 还需要确认上传结束。</summary>
        internal bool IsAvailable(bool cnb) => cnb ? Size > 0 : State == "uploaded" && Size is null or > 0;
    }
}
