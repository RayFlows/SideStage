/*
 * 文件职责：按本机版本和用户选择的渠道，判断是否需要先安装过渡版本或暂缓更新。
 * 每次检查只给出下一版，安装仍由用户确认。规则里只允许出现核对过的发行记录和版本范围。
 */
using Microsoft.Win32;

namespace Sidetto.App;

internal sealed record UpdateCompatibility(bool Paused, ReleaseOffer? Next, HashSet<string> Blocked)
{
    /// <summary>检查更新、下载和安装共用。已打开的窗口也要服从新收到的暂停或改道规则。</summary>
    internal bool Allows(ReleaseOffer offer) => !Paused && !Blocked.Contains(offer.Version.Text) &&
        (Next == null || Next.Version == offer.Version && Next.Installer == offer.Installer && Next.CacheInstaller == offer.CacheInstaller &&
         string.Equals(Next.ExpectedHash, offer.ExpectedHash, StringComparison.OrdinalIgnoreCase) &&
         Next.Sources.SequenceEqual(offer.Sources));
}

internal sealed partial class SignedProjectFeed
{
    private const string CompatibilityPath = "v2/compatibility";
    private const string CacheName = "SignedUpdateCompatibility";
    private sealed record Rule(string Action, string? Version, string? Channel, string? MinVersion,
        string? MaxVersion, Release? Release, string? Entry);
    private sealed record Route(ReleaseVersion Min, ReleaseVersion Max, string Channel, ReleaseOffer? Target);
    private sealed record Policy(long Issued, long Expires, List<Route> Routes, HashSet<string> Blocked);
    private Policy? _lastPolicy;
    private readonly object _policyLock = new();
    internal string? CacheKey { get; init; }

    /// <summary>按完整清单验收。范围包含两端，同一订阅渠道不能同时命中两条规则。</summary>
    private Policy? ParsePolicy(byte[]? bytes)
    {
        var data = Verify<Rule>(bytes, CompatibilityPath);
        if (data?.Items is not { Length: <= 16 }) return null;
        Policy policy = new(data.Issued, data.Expires, [], []);
        foreach (var rule in data.Items)
        {
            if (rule is { Action: "block", Channel: null, MinVersion: null, MaxVersion: null, Release: null, Entry: null })
            {
                if (ReleaseVersion.Parse(rule.Version) is not { } blocked || !policy.Blocked.Add(blocked.Text)) return null;
                continue;
            }
            if (rule is not { Action: "pause" or "route", Version: null, Channel: "stable" or "preview" or "all" } ||
                ReleaseVersion.Parse(rule.MinVersion) is not { } min || ReleaseVersion.Parse(rule.MaxVersion) is not { } max ||
                min.CompareTo(max) > 0 || policy.Routes.Any(r => min.CompareTo(r.Max) <= 0 && max.CompareTo(r.Min) >= 0 &&
                    (r.Channel == "all" || rule.Channel == "all" || r.Channel == rule.Channel))) return null;

            ReleaseOffer? target = null;
            if (rule.Action == "route")
            {
                target = ParseRelease(rule.Release, rule.Entry);
                // 每一步都严格升版，过渡版本自身不会再次落入相同范围。
                if (target == null || target.Version.CompareTo(max) <= 0 ||
                    (rule.Channel != "preview" && target.Version.Channel != 3)) return null;
            }
            else if (rule.Release != null || rule.Entry != null) return null;
            policy.Routes.Add(new(min, max, rule.Channel, target));
        }
        return policy.Routes.Any(r => r.Target != null && policy.Blocked.Contains(r.Target.Version.Text)) ? null : policy;
    }

    /// <summary>只保存签过名的原文。短时断网、读取到旧副本或清单损坏时，继续用有效期内较新的规则。</summary>
    private Policy? LatestPolicy(byte[]? bytes)
    {
        var received = ParsePolicy(bytes);
        lock (_policyLock)
        {
            if (CacheKey != null)
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(CacheKey);
                    var saved = ParsePolicy(key?.GetValue(CacheName) as byte[]);
                    if (saved != null && saved.Issued > (_lastPolicy?.Issued ?? 0)) _lastPolicy = saved;
                }
                catch (Exception ex) when (UpdatePreferences.IsAccessError(ex)) { /* 保留窗口已收到的规则。 */ }
            }
            if (received != null && received.Issued > (_lastPolicy?.Issued ?? 0))
            {
                _lastPolicy = received;
                if (CacheKey != null)
                {
                    try
                    {
                        using var key = Registry.CurrentUser.CreateSubKey(CacheKey);
                        key.SetValue(CacheName, bytes!, RegistryValueKind.Binary);
                    }
                    catch (Exception ex) when (UpdatePreferences.IsAccessError(ex)) { /* 本次检查仍然生效。 */ }
                }
            }
            return _lastPolicy?.Expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? _lastPolicy : null;
        }
    }

    /// <summary>关闭测试版推送时只使用正式渠道，即使当前装的是测试版。</summary>
    internal async Task<UpdateCompatibility> ReadCompatibilityAsync(ReleaseVersion current, bool previews, CancellationToken token)
    {
        var bytes = await ReadAsync(CompatibilityPath, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var policy = LatestPolicy(bytes);
        string channel = previews ? "preview" : "stable";
        var route = policy?.Routes.Find(r => (r.Channel == "all" || r.Channel == channel) &&
            current.CompareTo(r.Min) >= 0 && current.CompareTo(r.Max) <= 0);
        return new(route is { Target: null }, route?.Target, policy?.Blocked ?? []);
    }
}
