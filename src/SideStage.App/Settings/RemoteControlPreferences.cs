/*
 * 文件职责：分别记住当前账户对 UU 和 ToDesk 主桌面恢复的选择。
 * 默认值：各项均关闭。临时用普通权限运行时，由窗口禁用入口并保留原有偏好。
 */
using Microsoft.Win32;

namespace SideStage.App;

/// <summary>一次写入两个关联选项，避免重新开启主开关时意外恢复无人值守断线权限。</summary>
internal readonly record struct RemoteControlPreferences(bool Enabled, bool Automatic)
{
    private const string Name = "UuMainDesktop";

    /// <summary>只接受已定义的三种模式。缺失、旧版本和无效值都保持关闭。</summary>
    internal static RemoteControlPreferences Read(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(Name) switch
        {
            1 => new(true, false),
            2 => new(true, true),
            _ => default,
        };
    }

    /// <summary>只写当前用户的 UU 设置。关闭主开关时一并撤销运行期间的自动恢复。</summary>
    internal void Write(string path)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(Name, !Enabled ? 0 : Automatic ? 2 : 1, RegistryValueKind.DWord);
    }
}

/// <summary>ToDesk 每次远控都可能需要切换，单独保存用户对自动断开并重连的选择。</summary>
internal static class ToDeskPreferences
{
    private const string Name = "ToDeskMainDesktop";

    /// <summary>仅在用户明确开启后生效。</summary>
    internal static bool Read(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(Name) is 1;
    }

    /// <summary>只写 ToDesk 的选择，保留 UU 的设置。</summary>
    internal static void Write(string path, bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(Name, enabled ? 1 : 0, RegistryValueKind.DWord);
    }
}
