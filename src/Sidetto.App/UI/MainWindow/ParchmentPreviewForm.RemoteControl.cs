/*
 * 文件职责：管理 UU 远程的两个开关，把 UU 和 ToDesk 的恢复请求接到当前预览窗口。
 * 生命周期：首次连接在原生登录完成后检查，原有子会话在连接前检查，运行期间只观察本窗口的目标。
 * 操作边界：保留正常的登录和解锁界面。用户断开、注销、安装更新或关闭窗口时取消旧的重连意图。
 */
using System.Security;
using Sidetto.Core.Sessions;
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.App;

internal sealed partial class ParchmentPreviewForm : IRemoteControlHost
{
    private const string UuMainNote =
        $"连接子会话时，{Program.DisplayName} 会检查 UU 远程当前连接的是主桌面还是子会话。" +
        $"UU 重启或更新后重新连入子会话时，{Program.DisplayName} 会提醒您恢复主桌面控制。" +
        $"恢复过程中会暂时重新连接当前子会话。\n如果您使用 UU 且不清楚这个功能，请保持开启。";
    private static string UuMainBrief =>
        $"连接子会话时，{Program.DisplayName} 会防止 UU 远程直接连到子会话中。";
    private const string UuAutoBrief = "开启后，上述操作将自动帮您执行。";
    private static string UuAutoNote =>
        $"开启后，{Program.DisplayName} 会在运行期间发现 UU 重新连入子会话时，自动执行恢复主桌面的操作。" +
        "恢复时会暂时断开并重新连接当前子会话，子会话中的程序会继续保留。";
    private readonly RemoteControlCoordinator _remoteControl;
    private RemoteControlPreferences _remotePreferences;
    private SettingsSwitch? _keepUuMain, _autoRestoreUu;
    private PaperInfoButton? _uuPrivilegeWarning;
    private SettingsActionRow? _restoreUu;
    private SettingsCaption? _uuAutoNote;
    private bool _checkUuAfterLogin;
    private bool _useSavedForConnection;
    private RemoteTarget? _observedRemoteTarget;
    private RemoteReminder? _uuReminder;
    private RemoteStream? _remindedStream;
    private bool _hideUuReminder;
    private SettingsActionRow? _enableUuReminder;

    /// <summary>连接前即可判断本次是否允许恢复 UU，独立于设置页的创建与销毁。</summary>
    internal bool UuEnabled => _administrator == true && _remotePreferences.Enabled;

    /// <summary>按连接使用的远端像素尺寸判断主屏是否变成了子会话的分辨率。</summary>
    Size IRemoteControlHost.ChildResolution => _previewPanel.Settings.Resolution.ToSize();

    /// <summary>分别说明连接时的检查和运行中的询问。主开关关闭时也能看到自动恢复的用途。</summary>
    private void AddRemoteControlSettings(TableLayoutPanel options)
    {
        _uuPrivilegeWarning = AddRemoteHeading(options, "UU 远程", RemoteAppIcon.Uu(_drawerArrowFont),
            "UU 远程权限提示", null);
        SettingsList main = new();
        _keepUuMain = new SettingsSwitch("保持 UU 远程连接主桌面", _bodyFont,
            new PaperInfoButton(_drawerArrowFont, _labelFont, "保持 UU 远程连接主桌面",
                UuMainNote));
        _restoreUu = new SettingsActionRow("恢复主桌面串流…", _bodyFont, RestoreUuManually) { Visible = false };
        main.AddRow(_keepUuMain);
        main.AddRow(_restoreUu);
        _enableUuReminder = new SettingsActionRow("恢复 UU 远程提醒", _bodyFont, (_, _) => HideUuReminder(false));
        main.AddRow(_enableUuReminder);
        options.Controls.Add(main);
        options.Controls.Add(SettingsCaption.Footnote(UuMainBrief, _labelFont));

        SettingsList automatic = new(topGap: 12);
        _autoRestoreUu = new SettingsSwitch("运行期间自动恢复", _bodyFont,
            new PaperInfoButton(_drawerArrowFont, _labelFont, "运行期间自动恢复",
                UuAutoNote));
        automatic.AddRow(_autoRestoreUu);
        options.Controls.Add(automatic);
        _uuAutoNote = SettingsCaption.Footnote(UuAutoBrief, _labelFont);
        options.Controls.Add(_uuAutoNote);
        ApplyRemoteControlPrivilege(_administrator == true);
    }

    /// <summary>普通权限只限制当前窗口，读取偏好时禁止触发开关的保存回调。</summary>
    private void ApplyRemoteControlPrivilege(bool allowed)
    {
        if (!allowed) CancelRemoteControl();
        if (_keepUuMain == null || _autoRestoreUu == null || _uuPrivilegeWarning == null || _uuAutoNote == null) return;
        _keepUuMain.CheckedChanged -= ChangeRemoteControl;
        _autoRestoreUu.CheckedChanged -= ChangeRemoteControl;
        _keepUuMain.Checked = allowed && _remotePreferences.Enabled;
        _autoRestoreUu.Checked = _keepUuMain.Checked && _remotePreferences.Automatic;
        _keepUuMain.AccessibleDescription = allowed ? UuMainNote : AdministratorPrivilegeHint;
        _uuPrivilegeWarning.Visible = !allowed;
        _keepUuMain.CheckedChanged += ChangeRemoteControl;
        _autoRestoreUu.CheckedChanged += ChangeRemoteControl;
        _uuAutoNote.Text = UuAutoBrief;
        _autoRestoreUu.AccessibleDescription = allowed ? UuAutoNote : AdministratorPrivilegeHint;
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
        RefreshAssistantSettings();
        if (_enableUuReminder != null) _enableUuReminder.Visible = _hideUuReminder;
        if (_autoRestoreToDesk != null) _autoRestoreToDesk.Enabled = _administrator == true && !_remoteControl.Active;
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
        bool assistant = AssistantAllowed && _assistant?.Ready == true && verified == _assistantChild;
        RemoteTarget? connected = null;
        _remoteControl.RefreshPause(Environment.TickCount64);
        if (ready && (UuEnabled || ToDeskEnabled || assistant) && Enabled && !_preparingUpdate && !_confirmingClose && !_remoteControl.Active &&
            parent.IsDesktopReady && parent.StateQueryError == null && verified is { } child && child != parent.Id)
        {
            var target = new RemoteTarget(parent.Id, child);
            connected = target;
            if (UuEnabled && _checkUuAfterLogin)
            {
                _checkUuAfterLogin = false;
                _ = _remoteControl.RunAsync(RemoteCheck.FirstLogin, target);
            }
            else if (UuEnabled || assistant) _remoteControl.Observe(target, _remotePreferences.Automatic, observeOnly: !UuEnabled);
            if (ToDeskEnabled || assistant) _remoteControl.ObserveToDesk(target, observeOnly: !ToDeskEnabled);
        }
        _observedRemoteTarget = connected;
        if (_uuReminder != null && (connected == null || _remoteControl.Active || _remoteControl.Pause.Paused ||
            _remindedStream != _remoteControl.UuStream)) _uuReminder.Close();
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
        _uuReminder?.Close();
        _remindedStream = null;
        _remoteControl.Cancel();
    }

    /// <summary>每次跨越异步边界都按当前父子关系核对，阻止操作其他窗口接管的子会话。</summary>
    RemoteLink IRemoteControlHost.ReadLink(RemoteTarget target)
    {
        bool allowed = _remoteControl.AssistantRequest ? AssistantAllowed && _assistantChild == target.Child :
            _remoteControl.CheckingToDesk ? ToDeskEnabled : UuEnabled;
        if (!allowed || IsDisposed || Disposing || _confirmingClose || _preparingUpdate || _audioReconnect.Active)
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
    bool? IRemoteControlHost.ConfirmRecovery(bool manual)
    {
        if (!Enabled || _modeDialogOpen || _preparingUpdate || _backgroundWindow is { IsDisposed: false } ||
            WindowState == FormWindowState.Minimized ||
            ActiveForm is not { } active || (active != this && active != _wing)) return null;
        if (!manual)
        {
            ShowUuReminder();
            return null;
        }
        _uuReminder?.Close();
        using var dialog = new PaperDialog(Program.DisplayName, "将 UU 远程切回主桌面？",
            $"恢复时，UU 远程会短暂断开，{Program.DisplayName} 会重新连接原来的子会话。子会话中的程序会保留，正在运行的脚本可能暂停。");
        dialog.AddConfirmation("立即恢复", "稍后处理");
        return dialog.ShowDialog(this) == DialogResult.OK;
    }

    /// <summary>主桌面只显示一次。同一串流由助手处理后，旧提醒随即失效。</summary>
    private void ShowUuReminder()
    {
        if (_hideUuReminder || _uuReminder != null || _remoteControl.UuStream is not { } stream ||
            _remindedStream == stream || _observedRemoteTarget is not { } target || target.Child != stream.Session) return;
        var reminder = _uuReminder = new RemoteReminder();
        _remindedStream = stream;
        reminder.FormClosed += (_, _) =>
        {
            _uuReminder = null;
            if (reminder.Suppress) HideUuReminder(true);
            if (reminder.Restore && !Disposing && !_confirmingClose && !_preparingUpdate && UuEnabled &&
                _observedRemoteTarget == target && _remoteControl.UuStream == stream && CurrentProgress == null)
                _ = _remoteControl.RunAsync(RemoteCheck.ConfirmedUu, target);
        };
        reminder.Show(this);
    }

    /// <summary>只记住主桌面的提醒偏好，手动操作和自动恢复仍沿用原来的选择。</summary>
    private void HideUuReminder(bool hidden)
    {
        _hideUuReminder = hidden;
        if (!hidden) _remindedStream = null;
        if (_enableUuReminder != null) _enableUuReminder.Visible = hidden;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(_settingsKey);
            key.SetValue("HideUuReminder", hidden ? 1 : 0);
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        { AppendLog("UU 远程提醒偏好仅在本次运行中生效。", LogLevel.Warning); }
    }

    /// <summary>使用本窗口已经验证的预览断开，保留所有子会话程序。</summary>
    void IRemoteControlHost.Disconnect(RemoteTarget target)
    {
        var preview = _previewPanel.PreviewControl;
        if (!Enabled || _preparingUpdate || _confirmingClose || preview.VerifyConnectedChildSession().Id != target.Child)
            throw new InvalidOperationException("原来的预览目标已变化。");
        _recovery.Cancel();
        BeginReconnect();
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
    void IRemoteControlHost.Report(string message, LogLevel level)
    {
        _assistantActivity = level == LogLevel.Info ? message : "远程连接检查未完成，请查看主桌面的活动日志。";
        AppendLog(message, level);
    }
}
