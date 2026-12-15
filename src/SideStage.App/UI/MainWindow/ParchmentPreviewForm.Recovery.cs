/*
 * 文件名称：ParchmentPreviewForm.Recovery.cs
 * 文件职责：管理高级设置中的父桌面恢复开关，过滤并转发当前窗口收到的 Windows 会话通知。
 * 操作边界：只有本窗口连接过的子会话可以参与恢复。主动锁屏、关闭子会话连接、关闭开关都会解除待恢复目标。
 */
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using SideStage.Core.Sessions;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private const string RecoveryIssueUrl = "https://github.com/RayFlows/SideStage/issues/5";
    private const string RecoveryFooter = "如果您不知道这是在干什么，请保持开启按钮。";
    private const string RecoveryNote = "远程桌面断开且子会话输入失效时，尝试将主桌面接回空闲的本机控制台，再检查子会话输入。接回后，本机显示器可能直接显示你的桌面。主动锁屏会保留锁定状态。此功能需要管理员权限。";
    private readonly bool _watchSessionChanges;
    private readonly ParentRecovery _recovery;
    private SettingsSwitch? _recoverParent;
    private PaperInfoButton? _recoveryWarning;
    private bool _recoveryRequested;
    private bool _registeredForSessions;
    private int _observedSessionId;

    /// <summary>把说明放在开关紧邻的分组标题右端，鼠标、触控和键盘均可打开。</summary>
    private void AddRecoverySettings(TableLayoutPanel options)
    {
        TableLayoutPanel heading = new() { Dock = DockStyle.Top, Margin = Padding.Empty, AutoSize = true, ColumnCount = 3 };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        DrawerMetrics.Margin(heading, 0, SectionGap, 0, 0);
        heading.Controls.Add(SectionHeading("主桌面恢复", compact: true), 0, 0);
        _recoveryWarning = PaperInfoButton.PrivilegeWarning(_drawerArrowFont, _labelFont, "主桌面恢复权限提示", AdministratorPrivilegeHint);
        _recoveryWarning.Visible = false;
        heading.Controls.Add(_recoveryWarning, 1, 0);
        heading.Controls.Add(new PaperInfoButton(_drawerArrowFont, _labelFont, "会话恢复说明", RecoveryNote,
            "查看 Issue #5", OpenRecoveryIssue, RecoveryFooter), 2, 0);
        options.Controls.Add(heading);
        var list = new SettingsList();
        _recoverParent = new SettingsSwitch("远程断开后接回主桌面", _bodyFont) { Enabled = false };
        try { _recoveryRequested = RecoveryPreferences.Read(_settingsKey); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            Shown += (_, _) => AppendLog("无法读取会话恢复设置，本次启动已关闭自动接回。", LogLevel.Warning);
        }
        _recoverParent.CheckedChanged += ChangeRecoveryPreference;
        list.AddRow(_recoverParent);
        options.Controls.Add(list);
    }

    /// <summary>按当前令牌更新开关与警示。临时限制只影响本次运行，保留用户已保存的偏好。</summary>
    private void ApplyRecoveryPrivilege(bool allowed)
    {
        if (_recoverParent == null || _recoveryWarning == null) return;
        _recoverParent.CheckedChanged -= ChangeRecoveryPreference;
        _recoverParent.Enabled = allowed;
        _recoverParent.Checked = allowed && _recoveryRequested;
        _recoverParent.AccessibleDescription = allowed ? null : AdministratorPrivilegeHint;
        _recoverParent.CheckedChanged += ChangeRecoveryPreference;
        _recoveryWarning.Visible = !allowed;
        if (!allowed) _recovery.Cancel();
    }

    /// <summary>用户激活链接时用默认浏览器打开固定的 GitHub 议题，系统未配置浏览器时记录原因。</summary>
    private void OpenRecoveryIssue()
    {
        try { using var browser = Process.Start(new ProcessStartInfo(RecoveryIssueUrl) { UseShellExecute = true }); }
        catch (Exception ex) when (IsDisplayable(ex)) { AppendLog($"无法打开 Issue #5：{ex.Message}", LogLevel.Warning); }
    }

    /// <summary>关闭立即取消本次等待，重新开启仅对以后的远程断开生效。</summary>
    private void ChangeRecoveryPreference(object? sender, EventArgs e)
    {
        if (_administrator != true) return;
        _recoveryRequested = _recoverParent!.Checked;
        _recovery.Cancel();
        try { RecoveryPreferences.Write(_settingsKey, _recoveryRequested); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            AppendLog("会话恢复开关在本次运行中已生效，但未能保存。", LogLevel.Warning);
        }
    }

    /// <summary>订阅本进程所在会话的通知，避免把其他用户或子桌面自己的断开当成触发条件。</summary>
    private void RegisterSessionChanges()
    {
        if (!_watchSessionChanges) return;
        using var own = Process.GetCurrentProcess();
        _observedSessionId = own.SessionId;
        _registeredForSessions = WTSRegisterSessionNotification(Handle, 0);
        if (!_registeredForSessions)
        {
            int error = Marshal.GetLastPInvokeError();
            BeginInvoke(() => AppendLog($"无法监听远程断开，会话恢复不可用（Windows {error}）。", LogLevel.Warning));
        }
    }

    /// <summary>根据本会话的 WTS 消息消费一次恢复资格。控制台接回本身产生的通知不打断输入复检。</summary>
    private void OnSessionChange(nint reason, nint session)
    {
        if (!_registeredForSessions || session != _observedSessionId) return;
        switch ((int)reason)
        {
            case 3: // WTS_REMOTE_CONNECT，用户重新从远端连入。
                _recovery.OnRemoteConnect();
                break;
            case 4: // WTS_REMOTE_DISCONNECT，与锁屏、关闭预览完全不同。
                _ = _recovery.OnRemoteDisconnectAsync(_administrator == true && _recoverParent?.Checked == true &&
                    !_confirmingClose && !_preparingUpdate);
                break;
            case 7: // WTS_SESSION_LOCK，锁屏不能单独触发恢复。
                // RDP 断开也可能同时产生锁屏通知。系统若已报告断开，保留上次活动绑定，
                // 仍须等到独立的远程断开通知；仅在活动桌面按 Win+L 则立即清除绑定。
                try
                {
                    _recovery.OnLock(_sessionInspector.GetCurrentSession().ConnectionState == SessionConnectionState.Disconnected);
                }
                catch (Exception ex) when (IsDisplayable(ex)) { _recovery.OnLock(disconnected: false); }
                break;
            case 8: // WTS_SESSION_UNLOCK，等待下一次活动父子会话核验。
                _recovery.OnUnlock();
                break;
            case 2: // WTS_CONSOLE_DISCONNECT
            case 6: // WTS_SESSION_LOGOFF
                _recovery.Cancel();
                break;
        }
    }

    /// <summary>销毁窗口句柄时解除订阅，后续新句柄将独立注册。</summary>
    private void UnregisterSessionChanges()
    {
        _recovery.Cancel();
        if (_registeredForSessions) WTSUnRegisterSessionNotification(Handle);
        _registeredForSessions = false;
    }

    /// <summary>让 Windows 向本窗口发送 WM_WTSSESSION_CHANGE。</summary>
    [DllImport("wtsapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    /// <summary>注销当前 HWND 的会话消息订阅。</summary>
    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern bool WTSUnRegisterSessionNotification(nint window);
}
