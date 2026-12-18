/*
 * 文件职责：侧栏和经典窗口共用的保存前检查。把 Windows 返回的原因转换成用户能处理的提示。
 * 触发时机：只处理用户本次提交的输入。打开设置、读取保存项和连接子会话时都不额外验证。
 * 生命周期：等待 Windows 返回期间可以关闭编辑页。页面已关闭时丢弃结果，保留原来的凭据。
 */
using System.ComponentModel;
using SideStage.Windows.Platform.Windows;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed class CredentialSaveCheck
{
    private readonly Func<WindowsChildSessionCredentials, Task> _verify;

    /// <summary>同一个窗口一次只提交一份凭据，等待期间暂停使用旧凭据发起连接。</summary>
    internal bool IsChecking { get; private set; }

    /// <summary>正式窗口在后台交给 Windows 验证。窗口测试提供模拟结果，避免向 Windows 提交测试密码。</summary>
    internal CredentialSaveCheck(Func<WindowsChildSessionCredentials, Task>? verify = null)
    {
        _verify = verify ?? (credentials => Task.Run(() => WindowsChildSessionCredentialVerifier.Verify(credentials)));
    }

    /// <summary>检查通过，或验证服务受限且用户确认继续时，允许原来的编辑页保存本次输入。</summary>
    internal async Task<bool> CanSaveAsync(Control editor, WindowsChildSessionCredentials credentials, Action<string> showError)
    {
        if (IsChecking) return false;
        IsChecking = true;
        try
        {
            await _verify(credentials);
            return editor.Visible && !editor.IsDisposed;
        }
        catch (Win32Exception error)
        {
            if (editor.IsDisposed || !editor.Visible) return false;
            var (message, canContinue) = Explain(error.NativeErrorCode);
            if (!canContinue)
            {
                showError(message);
                return false;
            }

            // 域不可达、网络登录受限时，Windows 仍有可能允许远程桌面登录。默认取消更改。
            return PaperDialog.Confirm(PaperDialog.FindDialogOwner(editor), "暂时无法验证登录凭据",
                $"{message}\n\n如果已有保存的凭据，继续保存会将其替换。下次连接时，Windows 可能会要求您重新输入密码。", "仍然保存")
                && !editor.IsDisposed && editor.Visible;
        }
        finally { IsChecking = false; }
    }

    /// <summary>按 Windows 错误码解释失败原因。密码和 PIN 都可以是纯数字，仅凭输入内容无法区分。</summary>
    internal static (string Message, bool CanContinue) Explain(int error) => error switch
    {
        86 or 1326 => ("账户名或密码有误。请检查账户名和密码的大小写。如果您刚才填的是 PIN，请改用 Windows 账户密码。", false),
        1317 or 2202 => ("找不到这个 Windows 账户。请检查账户名，域账户还需要核对所属域。", false),
        1909 => ("账户已锁定。请等账户解锁后再试，或联系管理员。", false),
        1331 => ("账户已被禁用。请联系管理员启用账户。", false),
        1793 => ("账户已过期。请联系管理员。", false),
        1330 or 1907 => ("Windows 要求更改密码。请先在 Windows 中修改密码，再保存新密码。", false),
        1328 => ("当前时间不在此账户允许登录的时段内。请稍后再试。", false),
        1329 => ("此账户无法在这台电脑上登录。请核对账户或联系管理员。", false),
        1327 or 1260 => ("Windows 限制了此账户的登录方式。请检查账户的登录设置或联系管理员。", false),
        1355 => ("找不到指定的域，或暂时无法连接。请核对所属域和网络连接。本机账户的所属域留空即可。", false),
        1311 => ("Windows 暂时无法连接登录服务器。请检查公司或学校的网络连接。", true),
        1385 => ("此账户的登录策略限制了本次验证。您可以在连接子会话时再由 Windows 检查。", true),
        _ => ($"Windows 暂时无法验证登录凭据（错误码 {error}）。请稍后再试。", false),
    };
}
