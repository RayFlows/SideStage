/*
 * 文件职责：分别记住是否启用子会话助手、主桌面是否允许助手发起恢复。
 * 当前权限和临时重连状态只影响本次使用。
 */
using Microsoft.Win32;

namespace Sidetto.App;

internal readonly record struct AssistantPreferences(bool Enabled, bool AllowRestore)
{
    private const string Startup = "ChildAssistantEnabled";
    private const string Restore = "ChildAssistantAllowRestore";

    /// <summary>首次连接默认显示助手并提供手动恢复入口。只接受有效的开关值，自动恢复仍由各远控应用单独设置。</summary>
    internal static AssistantPreferences Read(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return new(key?.GetValue(Startup) is null or 1, key?.GetValue(Restore) is null or 1);
    }

    /// <summary>只保存本次更改的一项，避免影响其他窗口保存的选择。</summary>
    internal static void WriteEnabled(string path, bool enabled) => Write(path, Startup, enabled);
    internal static void WriteAllowRestore(string path, bool allowed) => Write(path, Restore, allowed);

    private static void Write(string path, string name, bool value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
    }
}
