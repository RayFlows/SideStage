/*
 * 文件职责：在用户保存子会话凭据前，将本次输入交给本机 Windows 验证一次。
 * 验证范围：使用网络登录类型检查密码，不建立 RDP 连接，不加载桌面，也不检查远程桌面登录权限。
 * 安全边界：验证失败可能计入账户锁定次数，不重试或轮换域名。立即归还令牌并擦除原生密码副本。
 */
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.Windows.Platform.Windows;

/// <summary>验证用户主动提交的 Windows 账户和密码，凭据的读写由调用方另行处理。</summary>
public static class WindowsChildSessionCredentialVerifier
{
    private const int LogonNetwork = 3;
    private const int DefaultProvider = 0;

    /// <summary>请 Windows 验证一次密码。域账户可能需要等待域控制器响应，界面线程应在后台调用。</summary>
    /// <param name="credentials">本次填写的凭据，调用结束前由调用方保持有效。</param>
    /// <exception cref="ArgumentException">账户和域的填写格式有误。</exception>
    /// <exception cref="Win32Exception">验证未通过或 Windows 无法完成验证，具体原因见 NativeErrorCode。</exception>
    public static void Verify(WindowsChildSessionCredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        var (user, domain) = ResolveAccount(credentials.UserName, credentials.Domain);
        using var password = credentials.CopyPassword();
        nint buffer = Marshal.SecureStringToGlobalAllocUnicode(password);
        try
        {
            bool accepted = LogonUser(user, domain, buffer, LogonNetwork, DefaultProvider, out var token);
            int error = Marshal.GetLastPInvokeError();
            using (token)
            {
                if (!accepted) throw new Win32Exception(error, "Windows 未能验证登录凭据。");
            }
        }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(buffer); }
    }

    /// <summary>按凭据库读回时的规则拆分「域\账户」。本机短名限定本机，单独填写的 UPN 使用空指针。</summary>
    internal static (string User, string? Domain) ResolveAccount(string user, string domain)
    {
        int separator = user.IndexOf('\\');
        if (separator >= 0)
        {
            if (domain.Length != 0)
                throw new ArgumentException("账户名已包含域，请清空高级选项里的所属域。");
            domain = user[..separator];
            user = user[(separator + 1)..];
            if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(user) ||
                domain != domain.Trim() || user != user.Trim())
                throw new ArgumentException("请按「域\\账户名」填写，或在高级选项里单独填写所属域。");
        }
        if (domain.Contains('\\') || user.Contains('\\') || user.Contains('\0') || domain.Contains('\0'))
            throw new ArgumentException("请检查 Windows 账户名和所属域的格式。");

        // MicrosoftAccount\邮箱等显式限定的账户保留原域，不能把其中的邮箱单独当作 UPN。
        if (domain.Length > 0) return (user, domain);
        return (user, user.Contains('@') ? null : ".");
    }

    /// <summary>调用 Windows 登录接口。密码指针由调用方清理，返回的令牌仅用于本次验证。</summary>
    [DllImport("advapi32.dll", EntryPoint = "LogonUserW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUser(string user, string? domain, nint password, int type, int provider,
        out SafeAccessTokenHandle token);
}
