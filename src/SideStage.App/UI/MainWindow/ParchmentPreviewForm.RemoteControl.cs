/*
 * 文件职责：把 UU 远程的两个开关、权限提示和主桌面串流恢复接到当前预览窗口。
 * 生命周期：首次连接在原生登录完成后检查，原有子会话在连接前检查，运行期间只观察本窗口的目标。
 * 操作边界：保留正常的登录和解锁界面。用户断开、注销、安装更新或关闭窗口时取消旧的重连意图。
 */
using System.Security;
using SideStage.Core.Sessions;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm : IRemoteControlHost
{
    private readonly RemoteControlCoordinator _remoteControl;
    private RemoteControlPreferences _remotePreferences;
    private SettingsSwitch? _keepUuMain, _autoRestoreUu;
    private PaperInfoButton? _uuPrivilegeWarning;
    private SettingsActionRow? _restoreUu;
    private Label? _uuNote;
    private bool _checkUuAfterLogin;
    private bool _useSavedForConnection;
    private RemoteTarget? _observedRemoteTarget;

    /// <summary>连接前即可判断本次是否允许恢复 UU，独立于设置页的创建与销毁。</summary>
    internal bool UuEnabled => _administrator == true && _remotePreferences.Enabled;

    /// <summary>按连接使用的远端像素尺寸判断主屏是否变成了子会话的分辨率。</summary>
    Size IRemoteControlHost.ChildResolution => _previewPanel.Settings.Resolution.ToSize();

    /// <summary>首次安装只显示主开关。用户展开后可以选择是否允许运行中的预览短暂断开。</summary>
    private void AddRemoteControlSettings(TableLayoutPanel options)
    {
        _uuPrivilegeWarning = AddRemoteHeading(options, "UU 远程", RemoteAppIcon.Uu(_drawerArrowFont),
            "UU 远程权限提示", new PaperInfoButton(_drawerArrowFont, _labelFont, "UU 远程恢复说明",
                "恢复时会结束子会话里的 UU 串流进程，等待 UU 服务重新启动串流。正在进行的远控会中断。" +
                $"恢复后两分钟内，如果主屏分辨率变得和子会话一样，{Program.DisplayName} 会尝试还原一次主屏分辨率和刷新率。"));
        SettingsList list = new();
        _keepUuMain = new SettingsSwitch("保持 UU 远程连接主桌面", _bodyFont);
        _autoRestoreUu = new SettingsSwitch("运行期间自动恢复", _bodyFont);
        _restoreUu = new SettingsActionRow("恢复主桌面串流…", _bodyFont, RestoreUuManually) { Visible = false };
        list.AddRow(_keepUuMain);
        list.AddRow(_autoRestoreUu);
        list.AddRow(_restoreUu);
        options.Controls.Add(list);
        _uuNote = SettingsCaption.Footnote(string.Empty, _labelFont);
        options.Controls.Add(_uuNote);
        ApplyRemoteControlPrivilege(_administrator == true);
    }

    /// <summary>普通权限只限制当前窗口，读取偏好时禁止触发开关的保存回调。</summary>
    private void ApplyRemoteControlPrivilege(bool allowed)
    {
        if (!allowed) CancelRemoteControl();
        if (_keepUuMain == null || _autoRestoreUu == null || _uuPrivilegeWarning == null) return;
        _keepUuMain.CheckedChanged -= ChangeRemoteControl;
        _autoRestoreUu.CheckedChanged -= ChangeRemoteControl;
        _keepUuMain.Checked = allowed && _remotePreferences.Enabled;
        _autoRestoreUu.Checked = _keepUuMain.Checked && _remotePreferences.Automatic;
        _keepUuMain.AccessibleDescription = allowed ? null : AdministratorPrivilegeHint;
        _uuPrivilegeWarning.Visible = !allowed;
        _keepUuMain.CheckedChanged += ChangeRemoteControl;
        _autoRestoreUu.CheckedChanged += ChangeRemoteControl;
        _autoRestoreUu.Visible = _keepUuMain.Checked;
        _uuNote!.Text = _keepUuMain.Checked
            ? "恢复时 RDP 和 UU 会短暂断开，可能影响正在运行的任务。关闭自动恢复后，运行期间会先询问您。"
            : "用手机连接时，如果看到的是子会话，开启此项可尝试切回主桌面。恢复期间远程连接会短暂中断。";
        RefreshRemoteRows();
    }

    /// <summary>开关变动立即生效。关闭主开关同时清除自动断开的授权，避免下次开启时意外断线。</summary>
    private void ChangeRemoteControl(object? sender, EventArgs e)
    {
        if (_administrator != true || _remoteControl.Active)
        {
            ApplyRemoteControlPrivilege(_administrator == true);
            return;
        }
        CancelRemoteControl();
        bool enabled = _keepUuMain!.Checked;
        _remotePreferences = new(enabled, enabled && _autoRestoreUu!.Checked);
        ApplyRemoteControlPrivilege(true);
        try { _remotePreferences.Write(_settingsKey); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            AppendLog("UU 远程设置在本次运行中已生效，但未能保存。", LogLevel.Warning);
        }
        AppendLog(!enabled ? "已关闭 UU 主桌面串流恢复。" : _remotePreferences.Automatic
            ? "已启用 UU 主桌面串流恢复，运行期间允许自动重连。"
            : "已启用 UU 主桌面串流恢复，运行期间将先询问。");
    }

    /// <summary>只在对应的连接上保留手动恢复入口。交接中锁住设置，断开操作仍可取消等待。</summary>
    private void RefreshRemoteRows()
    {
        if (_keepUuMain == null || _autoRestoreUu == null || _restoreUu == null) return;
        _keepUuMain.Enabled = _administrator == true && !_remoteControl.Active;
        _autoRestoreUu.Enabled = UuEnabled && !_remoteControl.Active;
        _restoreUu.Visible = UuEnabled && _observedRemoteTarget is { } target && _remoteControl.Pending(target) && !_remoteControl.Active;
    }

    /// <summary>只处理 Windows 已确认断开的原子会话。新登录的检查延后到用户完成登录之后。</summary>
    private bool PrepareRemoteControl(bool useSaved)
    {
        CancelRemoteControl();
        _useSavedForConnection = useSaved;
        if (!UuEnabled) return false;
        var child = _sessionInspector.TryGetChildSession();
        _checkUuAfterLogin = child == null;
        if (child is not { IsChildSession: true, StateQueryError: null, ConnectionState: SessionConnectionState.Disconnected })
            return false;
        var parent = _sessionInspector.GetCurrentSession();
        if (!parent.IsDesktopReady || parent.StateQueryError.HasValue || parent.Id == child.Id ||
            parent.Id.Value == 0 || child.Id.Value == 0) return false;
        _ = _remoteControl.RunAsync(RemoteCheck.BeforeConnect, new(parent.Id, child.Id));
        return true;
    }

    /// <summary>只在本窗口已确认登录的桌面上发起观察。音频交接和安装更新各自拥有独立的断开流程。</summary>
    private void ObserveRemoteControl(SessionSnapshot parent, SessionId? verified)
    {
        var preview = _previewPanel.PreviewControl;
        bool ready = verified.HasValue && preview.LoginCompleted && !preview.DisconnectPending && !_audioReconnect.Active;
        RemoteTarget? connected = null;
        if (ready && UuEnabled && Enabled && !_preparingUpdate && !_confirmingClose && !_remoteControl.Active &&
            parent.IsDesktopReady && parent.StateQueryError == null && verified is { } child && child != parent.Id)
        {
            var target = new RemoteTarget(parent.Id, child);
            connected = target;
            if (_checkUuAfterLogin)
            {
                _checkUuAfterLogin = false;
                _ = _remoteControl.RunAsync(RemoteCheck.FirstLogin, target);
            }
            else _remoteControl.Observe(target, _remotePreferences.Automatic);
        }
        _observedRemoteTarget = connected;
        RefreshRemoteRows();
    }

    /// <summary>用户稍后回到侧栏时重新检查 UU，仍在子会话内才继续询问。</summary>
    private void RestoreUuManually(object? sender, EventArgs e)
    {
        if (!UuEnabled || _remoteControl.Active || _audioReconnect.Active ||
            _previewPanel.PreviewControl.VerifiedConnectionTarget is not { } child) return;
        RequestRemoteCheck(RemoteCheck.Manual, child);
    }

    /// <summary>用户手动断开时只安排恢复，不再连接。断开前的绑定必须来自本次已核验的连接。</summary>
    private void RestoreAfterDisconnect(SessionId? child)
    {
        if (!UuEnabled || child == null) return;
        RequestRemoteCheck(RemoteCheck.AfterDisconnect, child.Value);
    }

    /// <summary>手动入口遇到 Windows 查询失败时保留当前的连接状态，避免把串流查询错误显示为断开失败。</summary>
    private void RequestRemoteCheck(RemoteCheck reason, SessionId child)
    {
        try
        {
            var parent = _sessionInspector.GetCurrentSession();
            if (parent.IsDesktopReady && parent.StateQueryError == null)
                _ = _remoteControl.RunAsync(reason, new(parent.Id, child));
        }
        catch (Exception ex) when (IsDisplayable(ex))
        {
            AppendLog($"无法确认主桌面，已跳过 UU 串流恢复。{ex.Message}", LogLevel.Warning);
        }
    }

    /// <summary>在新的用户请求和窗口销毁前撤销旧的登录观察及后台操作。</summary>
    private void CancelRemoteControl()
    {
        _checkUuAfterLogin = false;
        _observedRemoteTarget = null;
        _remoteControl.Cancel();
    }

    /// <summary>每次跨越异步边界都按当前父子关系核对，阻止操作其他窗口接管的子会话。</summary>
    RemoteLink IRemoteControlHost.ReadLink(RemoteTarget target)
    {
        if (!UuEnabled || IsDisposed || Disposing || _confirmingClose || _preparingUpdate || _audioReconnect.Active)
            return RemoteLink.Invalid;
        var parent = _sessionInspector.GetCurrentSession();
        var child = _sessionInspector.TryGetChildSession();
        if (parent.Id != target.Parent || !parent.IsDesktopReady || parent.StateQueryError != null ||
            child is not { IsChildSession: true } || child.Id != target.Child || child.Id == parent.Id)
            return RemoteLink.Invalid;
        var preview = _previewPanel.PreviewControl;
        var state = preview.GetConnectionState();
        if (preview.DisconnectPending || child.StateQueryError != null) return RemoteLink.Changing;
        if (state == RdpPreviewConnectionState.Disconnected && child.ConnectionState == SessionConnectionState.Disconnected)
            return RemoteLink.Disconnected;
        if (state == RdpPreviewConnectionState.Connected && preview.LoginCompleted && child.IsDesktopReady &&
            preview.VerifiedConnectionTarget == child.Id) return RemoteLink.Connected;
        return RemoteLink.Changing;
    }

    /// <summary>在本窗口可以交互时询问。取消、Esc 和关窗均保留当前连接。</summary>
    bool? IRemoteControlHost.ConfirmRecovery()
    {
        if (!Enabled || _modeDialogOpen || _preparingUpdate || _backgroundWindow is { IsDisposed: false } ||
            WindowState == FormWindowState.Minimized ||
            ActiveForm is not { } active || (active != this && active != _wing)) return null;
        using var dialog = new PaperDialog(Program.DisplayName, "UU 远程已切换至子会话",
            $"恢复主桌面串流时，UU 远程和 RDP 会短暂断开。{Program.DisplayName} 将重新连接原来的子会话，期间可能影响正在运行的任务。");
        dialog.AddConfirmation("立即恢复", "稍后处理");
        return dialog.ShowDialog(active) == DialogResult.OK;
    }

    /// <summary>使用本窗口已经验证的预览断开，保留所有子会话程序。</summary>
    void IRemoteControlHost.Disconnect(RemoteTarget target)
    {
        var preview = _previewPanel.PreviewControl;
        if (!Enabled || _preparingUpdate || _confirmingClose || preview.VerifyConnectedChildSession().Id != target.Child)
            throw new InvalidOperationException("原来的预览目标已变化。");
        _recovery.Cancel();
        preview.DisconnectPreview();
    }

    /// <summary>每次重连才读取本机凭据，绑定原子会话编号，调用结束立即释放凭据。</summary>
    void IRemoteControlHost.Reconnect(RemoteTarget target)
    {
        // 用户选择直接连接时，不能在等待期间改用另一窗口刚保存的凭据。
        using var saved = _useSavedForConnection ? _credentialStore.Read() : null;
        _previewPanel.PreviewControl.ReconnectPreview(target.Child, saved);
    }

    /// <summary>复用活动日志的严重程度和本机日志保留策略。</summary>
    void IRemoteControlHost.Report(string message, LogLevel level) => AppendLog(message, level);
}
