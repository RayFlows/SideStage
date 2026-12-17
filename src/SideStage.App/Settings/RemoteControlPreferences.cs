/*
 * 文件职责：记住当前账户对 UU 主桌面串流和运行中自动恢复的选择。
 * 默认值：两个选项都关闭。临时用普通权限运行时，由窗口禁用入口并保留原有偏好。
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
