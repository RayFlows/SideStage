/*
 * 文件职责：读取 Sidetto 的签名清单。公告与更新分开订阅，版本范围在本机判断。
 * 信任边界：仅访问固定 HTTPS 地址，先用发行公钥验证原始字节，再读取类型、时效与内容。
 * 失败处理：公告静默跳过，更新回到已有的 GitHub 和 CNB 检查。离线构建不创建此客户端。
 */
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sidetto.App;

/// <summary>同一时间只投递一条重要公告，发布时间同时作为已读记录的顺序号。</summary>
internal sealed record ProjectNotice(long Published, long Expires, string Title, string Body);

internal sealed partial class SignedProjectFeed(HttpClient client, string publicKey)
{
    private const int MaxBytes = 128 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 8,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
    };
    private sealed record Envelope(byte[] Payload, byte[] Signature);
    private sealed record Document<T>(string Kind, long Issued, long Expires, T[] Items);
    private sealed record Message(string Title, string Body, string? MinVersion, string? MaxVersion);
    private sealed record Release(string Version, string Installer, string Sha256, long Size,
        string Notes, string Github, string Cnb);

    /// <summary>起止版本均包含在范围内。只显示可读的纯文本，拒绝隐藏的方向控制符。</summary>
    internal async Task<ProjectNotice?> ReadNoticeAsync(ReleaseVersion current, CancellationToken token)
    {
        var data = Verify<Message>(await ReadAsync("v1/notices", token).ConfigureAwait(false), "v1/notices");
        if (data?.Items is not [{ } item] || !Plain(item.Title, 36) || item.Title.Any(char.IsControl) ||
            !Plain(item.Body, 2000) || (item.MinVersion != null &&
            (ReleaseVersion.Parse(item.MinVersion) is not { } min || current.CompareTo(min) < 0)) ||
            (item.MaxVersion != null && (ReleaseVersion.Parse(item.MaxVersion) is not { } max || current.CompareTo(max) > 0)))
            return null;
        return new(data.Issued, data.Expires, item.Title, item.Body.ReplaceLineEndings());
    }

    private static bool Plain(string? text, int limit) => !string.IsNullOrWhiteSpace(text) && text.Length <= limit &&
        !text.Any(c => (char.IsControl(c) && c is not ('\r' or '\n')) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    /// <summary>只采用已核对两边附件的签名版本。下载地址由平台、同一发布者的仓库名和版本号组成。</summary>
    internal async Task<ReleaseOffer?> ReadUpdateAsync(ReleaseVersion current, bool previews, CancellationToken token)
    {
        var data = Verify<Release>(await ReadAsync("v1/updates", token).ConfigureAwait(false), "v1/updates");
        if (data?.Items is not { Length: 1 or 2 } items) return null;
        ReleaseOffer? best = null;
        foreach (var item in items)
        {
            if (ParseRelease(item) is not { } offer) return null;
            if ((!previews && offer.Version.Channel != 3) || offer.Version.CompareTo(best?.Version ?? current) <= 0) continue;
            best = offer;
        }
        return best;
    }

    /// <summary>普通更新和过渡版本共用同一套发布者、附件名和摘要检查。</summary>
    private static ReleaseOffer? ParseRelease(Release? item, string? entry = null)
    {
        if (item == null || ReleaseVersion.Parse(item.Version) is not { } version ||
            !Regex.IsMatch(item.Github ?? "", @"\ARayFlows/[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z") ||
            !Regex.IsMatch(item.Cnb ?? "", @"\Afouramstage/[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z") ||
            !Regex.IsMatch(item.Sha256 ?? "", @"\A[a-f0-9]{64}\z") ||
            item.Size is <= 0 or > 300 * 1024 * 1024 || !Plain(item.Notes, 16000)) return null;
        bool renamed = item.Installer == ReleaseOffer.InstallerName(version, true);
        if (entry != null)
        {
            if (entry is not ("SideStage.exe" or "Sidetto.exe") ||
                !Regex.IsMatch(item.Installer ?? "", @"\A[A-Za-z][A-Za-z0-9_-]{0,47}-" +
                    Regex.Escape(version.Text) + @"-Setup-x64\.exe\z")) return null;
            renamed = entry == "Sidetto.exe";
        }
        else if (!renamed && item.Installer != ReleaseOffer.InstallerName(version, false)) return null;
        string github = $"https://github.com/{item.Github}/releases";
        string cnb = $"https://cnb.cool/{item.Cnb}/-/releases";
        return new(version, new($"{github}/tag/v{version.Text}"), item.Notes,
            [new(true, new($"{cnb}/download/v{version.Text}/")), new(false, new($"{github}/download/v{version.Text}/"))],
            item.Sha256, renamed, item.Size) { AssetName = entry == null ? null : item.Installer };
    }

    /// <summary>每份清单最多等两秒，没有 Content-Length 时也限制实际读取量。</summary>
    private async Task<byte[]?> ReadAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var response = await client.GetAsync($"https://sidetto.scumaker.com/{path}.json",
                HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (response.StatusCode != System.Net.HttpStatusCode.OK ||
                response.Content.Headers.ContentLength is > MaxBytes) return null;
            await response.Content.LoadIntoBufferAsync(MaxBytes, deadline.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            return bytes;
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>网络响应和本机缓存都先验签，再检查用途与时效。</summary>
    private Document<T>? Verify<T>(byte[]? bytes, string path)
    {
        try
        {
            if (bytes is not { Length: > 0 and <= MaxBytes } || JsonSerializer.Deserialize<Envelope>(bytes, Json) is not
                { Payload.Length: > 0, Signature.Length: > 0 } envelope) return null;
            using RSA key = RSA.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (key.KeySize < 2048 || !key.VerifyData(envelope.Payload, envelope.Signature,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pss)) return null;
            var data = JsonSerializer.Deserialize<Document<T>>(envelope.Payload, Json);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return data != null && data.Kind == $"sidetto/{path}" && data.Issued > 0 && data.Issued <= now &&
                data.Expires > now && data.Expires - data.Issued <= 90 * 86400 ? data : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException)
        {
            return null;
        }
    }
}
