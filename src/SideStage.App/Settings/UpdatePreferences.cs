/*
 * 文件职责：管理当前用户的启动检查、测试版订阅、下载源和单版本跳过记录。
 * 兼容约定：沿用已有值名和类型。无法读取设置时不主动联网或弹窗，写入异常交给界面提示。
 */
using System.Security;
using Microsoft.Win32;

namespace SideStage.App;

/// <summary>使用宿主传入的注册表路径，允许验收程序与正式用户配置隔离。</summary>
internal sealed class UpdatePreferences(string path)
{
    private const string Startup = "CheckUpdatesOnStartup";
    private const string Preview = "ReceivePrereleaseUpdates";
    private const string Skipped = "SkippedUpdate";
    private const string DownloadSource = "UpdateDownloadSource";
    private const string NoticeRead = "AcknowledgedProjectNotice";

    /// <summary>公告和跳过版本分别保存。多窗口确认较新的公告后，旧窗口不再重复提示。</summary>
    internal bool HasReadNotice(long published)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(NoticeRead) is long previous && previous >= published;
    }

    internal void AcknowledgeNotice(long published)
    {
        if (!HasReadNotice(published)) Write(NoticeRead, published, RegistryValueKind.QWord);
    }

    /// <summary>首次运行默认检查；只有明确保存的 DWORD 零表示关闭。</summary>
    internal bool CheckOnStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue(Startup) is not 0;
        }
        catch (Exception ex) when (IsAccessError(ex)) { return false; }
    }

    /// <summary>首次运行联网测试版时记住订阅。离线版传入空版本，只读取已有偏好。</summary>
    internal bool ReceivePrereleases(ReleaseVersion? current)
    {
        try
        {
            if (current == null)
            {
                using var savedKey = Registry.CurrentUser.OpenSubKey(path);
                return savedKey?.GetValue(Preview) is 1;
            }
            using var key = Registry.CurrentUser.CreateSubKey(path);
            if (key.GetValue(Preview) is { } saved) return saved is 1;
            if (current.Channel == 3) return false;
            key.SetValue(Preview, 1, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex) when (IsAccessError(ex)) { return false; }
    }

    /// <summary>首次使用或记录损坏时优先选择 CNB。每次下载的地址由本次发布信息提供。</summary>
    internal bool PreferDomesticSource()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue(DownloadSource) is not "GitHub";
        }
        catch (Exception ex) when (IsAccessError(ex)) { return true; }
    }

    /// <summary>只记录用户选中的平台名，下载地址和版本号会随每次发行变化。</summary>
    internal void SetDownloadSource(bool domestic) => Write(DownloadSource, domestic ? "CNB" : "GitHub", RegistryValueKind.String);

    /// <summary>只在自动提示时比对完整版本号，手动检查不受影响。</summary>
    internal bool IsSkipped(string version)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return Equals(key?.GetValue(Skipped), version);
        }
        catch (Exception ex) when (IsAccessError(ex)) { return true; }
    }

    /// <summary>保存下次启动的检查开关，不改动渠道选择。</summary>
    internal void SetStartup(bool enabled) => Write(Startup, enabled ? 1 : 0, RegistryValueKind.DWord);

    /// <summary>保存用户明确选择的测试版订阅状态。</summary>
    internal void SetPrereleases(bool enabled) => Write(Preview, enabled ? 1 : 0, RegistryValueKind.DWord);

    /// <summary>替换上一次跳过的版本，不影响之后的新版本。</summary>
    internal void Skip(string version) => Write(Skipped, version, RegistryValueKind.String);

    /// <summary>只改动本次选择对应的一个值，保留同目录下的其他设置。</summary>
    private void Write(string name, object value, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(name, value, kind);
    }

    /// <summary>只将系统拒绝访问和配置存储故障视为可降级的异常。</summary>
    internal static bool IsAccessError(Exception ex) => ex is UnauthorizedAccessException or IOException or SecurityException;
}
