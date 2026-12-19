/*
 * 文件职责：在本窗口核验子会话后启动助手。主桌面保留授权和远控的实际处理，助手只显示本次连接的状态。
 */
using System.Security;
using Sidetto.Core.Sessions;

namespace Sidetto.App;

internal sealed partial class ParchmentPreviewForm
{
    private AssistantLink? _assistant;
    private SessionId? _assistantChild;
    private AssistantPreferences _assistantPreferences;
    private SettingsSwitch? _assistantEnabled, _assistantPermission;
    private SettingsActionRow? _openAssistant;
    private PaperInfoButton? _assistantWarning;
    private PaperComboBox? _pauseBox;
    private SettingsCaption? _pauseNote;
    private string _assistantActivity = "暂无远程连接记录。";
    internal bool AssistantEnabled => _assistantPreferences.Enabled;
    internal bool AssistantAllowed => AssistantEnabled && _administrator == true && _assistantPreferences.AllowRestore;
    private bool AutomaticRemote => ToDeskEnabled || (UuEnabled && _remotePreferences.Automatic);

    /// <summary>在首次连接前读取用户的选择，和设置页的生命周期分开。</summary>
    private void ReadAssistantSettings()
    {
        try { _assistantPreferences = AssistantPreferences.Read(_settingsKey); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            Shown += (_, _) => AppendLog("无法读取子会话助手设置，本次暂不启动助手。", LogLevel.Warning);
        }
    }

    /// <summary>助手的启动和显示独立于远控功能，后续功能在各自的分组内设置。</summary>
    private void AddAssistantSettings(TableLayoutPanel options)
    {
        options.SuspendLayout();
        options.Controls.Add(SectionHeading("常规", compact: true));
        var general = new SettingsList();
        _assistantEnabled = new SettingsSwitch("启用子会话助手", _bodyFont) { Checked = AssistantEnabled };
        _assistantEnabled.CheckedChanged += ChangeAssistantPreference;
        general.AddRow(_assistantEnabled);
        _openAssistant = new SettingsActionRow("展开助手", _bodyFont, (_, _) => _assistant?.RequestOpen());
        general.AddRow(_openAssistant);
        options.Controls.Add(general);
        options.Controls.Add(SettingsCaption.Footnote(
            "连接子会话时，助手会在桌面右下角展开。最小化后，点击系统托盘中的图标即可打开。", _labelFont));

        var title = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        DrawerMetrics.Margin(title, PaperFieldSurface.TextInset, SectionGap, 0, 6);
        title.Controls.Add(new SettingsCaption { Text = "远程连接", Font = _sectionFont,
            ForeColor = TextOnLight, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty });
        _assistantWarning = PaperInfoButton.PrivilegeWarning(_drawerArrowFont, _labelFont,
            "子会话助手权限提示", AdministratorPrivilegeHint);
        _assistantWarning.Margin = Padding.Empty;
        title.Controls.Add(_assistantWarning);
        options.Controls.Add(title);
        var group = new SettingsList();
        _assistantPermission = new SettingsSwitch("允许从子会话恢复主桌面", _bodyFont,
            new PaperInfoButton(_drawerArrowFont, _labelFont, "允许从子会话恢复主桌面",
                "开启后，操作子会话的人可以通过助手将 UU 远程或 ToDesk 切回主桌面，也可以暂停自动恢复。" +
                "恢复时会重新连接子会话，正在运行的脚本可能暂停。"));
        group.AddRow(_assistantPermission);
        options.Controls.Add(group);
        options.Controls.Add(SettingsCaption.Footnote("通过助手恢复后，其他设备可以操作您的主桌面。", _labelFont));
        var pause = new SettingsList(topGap: SectionGap);
        _pauseBox = new PaperComboBox("自动恢复") { Font = _bodyFont };
        AssistantPause.Fill(_pauseBox, ChangePause);
        pause.AddRow(_pauseBox);
        options.Controls.Add(pause);
        _pauseNote = SettingsCaption.Footnote("", _labelFont);
        options.Controls.Add(_pauseNote);
        RefreshAssistantSettings();
        options.Disposed += (_, _) =>
        {
            _assistantEnabled = _assistantPermission = null;
            _openAssistant = null;
            _assistantWarning = null;
            _pauseBox = null;
            _pauseNote = null;
        };
        options.ResumeLayout(true);
    }

    /// <summary>由主桌面的开关直接保存选择。关闭助手时立即收回托盘入口和未开始的操作。</summary>
    private void ChangeAssistantPreference(object? sender, EventArgs e)
    {
        if (sender is not SettingsSwitch toggle) return;
        bool startup = toggle == _assistantEnabled;
        if (_remoteControl.Active || (!startup && (!AssistantEnabled || _administrator != true)))
        {
            RefreshAssistantSettings();
            return;
        }
        _assistantPreferences = startup ? _assistantPreferences with { Enabled = toggle.Checked }
            : _assistantPreferences with { AllowRestore = toggle.Checked };
        if (!AssistantAllowed) _remoteControl.RevokeAssistant();
        if (startup && _assistant != null)
        {
            if (AssistantEnabled) _assistant.RequestOpen();
            else _ = _assistant.StopAsync();
        }
        try
        {
            if (startup) AssistantPreferences.WriteEnabled(_settingsKey, toggle.Checked);
            else AssistantPreferences.WriteAllowRestore(_settingsKey, toggle.Checked);
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            AppendLog("子会话助手设置在本次运行中已生效，但未能保存。", LogLevel.Warning);
        }
        RefreshAssistantSettings();
    }

    /// <summary>刷新剩余时间，不改变打开下拉列表时的临时选择。</summary>
    private void RefreshAssistantSettings()
    {
        if (_assistantEnabled == null || _openAssistant == null || _assistantPermission == null ||
            _pauseBox == null || _pauseNote == null || _assistantWarning == null) return;
        _assistantEnabled.Enabled = !_remoteControl.Active;
        _openAssistant.Visible = AssistantEnabled && _assistant != null && _assistantChild.HasValue &&
            _previewPanel.PreviewControl.VerifiedConnectionTarget == _assistantChild &&
            _previewPanel.PreviewControl.LoginCompleted && !_previewPanel.PreviewControl.DisconnectPending && CurrentProgress == null;
        _assistantWarning.Visible = _administrator != true;
        _assistantPermission.Enabled = AssistantEnabled && _administrator == true && !_remoteControl.Active;
        _assistantPermission.CheckedChanged -= ChangeAssistantPreference;
        _assistantPermission.Checked = AssistantAllowed;
        _assistantPermission.CheckedChanged += ChangeAssistantPreference;
        _pauseBox.Parent!.Visible = AutomaticRemote;
        _pauseBox.Enabled = !_remoteControl.Active;
        AssistantPause.Select(_pauseBox, _remoteControl.Pause.Action);
        _pauseNote.Visible = AutomaticRemote && _remoteControl.Pause.Paused;
        _pauseNote.Text = _remoteControl.Pause.Describe(Environment.TickCount64);
    }

    /// <summary>轮询只关联已经登录的实际目标。音频和远控的临时重连继续使用原来的窗口。</summary>
    private void SyncAssistant(SessionSnapshot? child, SessionId? verified)
    {
        if (_assistant == null || _preparingUpdate || _confirmingClose) return;
        if (_assistantChild.HasValue && child?.Id != _assistantChild && CurrentProgress == null)
        {
            _ = _assistant.StopAsync();
            _assistantChild = null;
            _remoteControl.ChangePause(AssistantAction.Resume);
            _assistantActivity = "暂无远程连接记录。";
        }
        if (child is not { IsChildSession: true, IsDesktopReady: true, StateQueryError: null } ||
            verified != child.Id || CurrentProgress != null || _remoteControl.CheckingFirstLogin || !_previewPanel.PreviewControl.LoginCompleted ||
            _previewPanel.PreviewControl.DisconnectPending) return;
        _assistantChild = child.Id;
        if (AssistantEnabled)
            _assistant.Attach(child.Id, () => AssistantState(child.Id), action => HandleAssistant(child.Id, action));
    }

    /// <summary>仅发送当前连接可显示的摘要。串流所在位置不能说明是否有人正在操作。</summary>
    private AssistantStatus AssistantState(SessionId child)
    {
        var target = _observedRemoteTarget;
        bool connected = target?.Child == child && !_preparingUpdate && !_confirmingClose && CurrentProgress == null;
        bool uu = (UuEnabled || AssistantAllowed) && connected && _remoteControl.UuStream?.Session == child;
        bool desk = (ToDeskEnabled || AssistantAllowed) && connected && _remoteControl.ToDeskStream?.Session == child;
        string state = CurrentProgress?.Status ?? (_previewPanel.PreviewControl.VerifiedConnectionTarget == child &&
            _previewPanel.PreviewControl.LoginCompleted ? "已连接" : "等待重新连接");
        return new(state,
            !UuEnabled && !AssistantAllowed ? "未开启主桌面恢复" : !connected ? "等待连接" : uu ? "串流位于子会话" :
                _remoteControl.UuStream?.Session == target?.Parent ? "串流位于主桌面" : "暂未检测到串流",
            !ToDeskEnabled && !AssistantAllowed ? "未开启主桌面恢复" : !connected ? "等待连接" :
                desk ? "已连入子会话" : _remoteControl.ToDeskStream?.Session == target?.Parent ? "已连入主桌面" : "暂未检测到远控",
            AssistantAllowed, uu, desk, AutomaticRemote && connected, _remoteControl.Pause.Describe(Environment.TickCount64),
            _assistantActivity, _remoteControl.Pause.Action);
    }

    /// <summary>重新核对授权和对应预览。助手无法指定会话编号，也无法打开主程序里的开关。</summary>
    private void HandleAssistant(SessionId child, AssistantAction action)
    {
        if (!AssistantAllowed || _assistant?.Ready != true || _assistantChild != child || _observedRemoteTarget is not { } target ||
            target.Child != child || !Enabled || CurrentProgress != null || _preparingUpdate || _confirmingClose) return;
        var state = AssistantState(child);
        if (action == AssistantAction.RestoreUu)
        {
            if (!state.CanRestoreUu) return;
            _uuReminder?.Close();
            _ = _remoteControl.RunAsync(RemoteCheck.AssistantUu, target);
        }
        else if (action == AssistantAction.RestoreToDesk)
        {
            if (state.CanRestoreToDesk) _ = _remoteControl.RunAsync(RemoteCheck.AssistantToDesk, target);
        }
        else ChangePause(action);
    }

    /// <summary>两个入口共用同一份临时暂停状态。退出主程序后保留原来的长期选择。</summary>
    private void ChangePause(AssistantAction action)
    {
        if (!AutomaticRemote || _remoteControl.Active) return;
        _remoteControl.ChangePause(action);
        _assistantActivity = _remoteControl.Pause.Paused ? "已暂停自动恢复。" : "已恢复自动处理。";
        AppendLog(_assistantActivity);
        RefreshAssistantSettings();
    }
}
