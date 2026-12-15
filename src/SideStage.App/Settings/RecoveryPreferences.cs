/*
 * 文件职责：读写当前用户的主桌面恢复偏好，保留已有注册表路径和 DWORD 语义。
 * 权限边界：本次是否有权执行恢复由宿主判断，临时权限不足不得修改这个偏好。
 */
using Microsoft.Win32;

namespace SideStage.App;

/// <summary>按指定的用户设置路径保存恢复开关，不执行任何会话操作。</summary>
internal static class RecoveryPreferences
{
    private const string Name = "RecoverDisconnectedParentToConsole";

    /// <summary>首次运行默认开启；只有 DWORD 的 1 表示显式开启，损坏的值按关闭处理。</summary>
    internal static bool Read(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(Name) is null or 1;
    }

    /// <summary>仅写入恢复选项，读写失败由宿主提示用户。</summary>
    internal static void Write(string path, bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(Name, enabled ? 1 : 0, RegistryValueKind.DWord);
    }
}
