/*
 * 文件职责：核对用户主动开启的鼠标转发所使用的 Windows 权限。
 * 只查询令牌。提权代理只信任同账户、已经提升的本机宿主。
 */
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace SideStage.Input;

internal static class MouseInputPermissions
{
    /// <summary>检查当前进程实际拥有的管理员权限，决定是否允许等权限的鼠标通道。</summary>
    internal static bool CurrentIsElevated()
    {
        using var current = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>查询目标进程的提升状态。请求同账户校验时，只有用户 SID 一致才返回成功。</summary>
    internal static bool? ProcessIsElevated(uint pid, bool requireSameUser = false)
    {
        using var process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process.IsInvalid || !OpenProcessToken(process, 8, out var token)) return null;
        using (token)
        {
            if (requireSameUser)
            {
                using var current = WindowsIdentity.GetCurrent();
                using var peer = new WindowsIdentity(token.DangerousGetHandle());
                if (current.User == null || peer.User != current.User) return false;
            }
            return GetTokenInformation(token, 20, out int elevated, sizeof(int), out _) ? elevated != 0 : null;
        }
    }

    /// <summary>取得查询用的内核进程句柄。</summary>
    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    /// <summary>只读取目标令牌。</summary>
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    /// <summary>读取 TokenElevation。</summary>
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int value, int size, out int needed);
}
