/*
 * 文件职责：在设置侧栏录入全局快捷键，并将 Windows 热键消息交给同一个设置入口。
 * 交互约定：打开已存在的侧栏会保留当前页面与凭据草稿；取消录入不会更改原设置。
 * 两个快捷键共用一套录入规则：打开高级设置、切换观看/控制模式。
 */
using SideStage.Input;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private enum HotkeyTarget { None, OpenSettings, ToggleWatchMode }

    private readonly SettingsHotkey _openSettingsHotkey = new();
    private readonly SettingsHotkey _toggleWatchModeHotkey = SettingsHotkey.ForWatchMode();
    private SettingsActionRow? _hotkeyRow;
    private SettingsActionRow? _toggleHotkeyRow;
    private HotkeyTarget _recordingTarget;
    private bool _hotkeyUnavailable;
    private bool _toggleHotkeyUnavailable;

    /// <summary>把当前组合直接显示在操作行上，点击后在本行录入。离开此行立即取消录入。</summary>
    private void AddSettingsHotkey(TableLayoutPanel options)
    {
        options.Controls.Add(SectionHeading("全局快捷键"));
        SettingsList group = new();
        _hotkeyRow = new SettingsActionRow("打开高级设置", _bodyFont,
            (_, _) => BeginHotkeyRecording(HotkeyTarget.OpenSettings));
        _hotkeyRow.AccessibleName = "打开高级设置的快捷键";
        _hotkeyRow.LostFocus += (_, _) => EndHotkeyRecording();
        group.AddRow(_hotkeyRow);

        _toggleHotkeyRow = new SettingsActionRow("切换观看模式", _bodyFont,
            (_, _) => BeginHotkeyRecording(HotkeyTarget.ToggleWatchMode));
        _toggleHotkeyRow.AccessibleName = "切换观看模式的快捷键";
        _toggleHotkeyRow.LostFocus += (_, _) => EndHotkeyRecording();
        group.AddRow(_toggleHotkeyRow);

        RefreshHotkeyCaption();
        options.Controls.Add(group);
    }

    /// <summary>每次创建窗口句柄时重新注册。发生冲突时保留用户偏好，并允许在设置中改键。</summary>
    private void RegisterSettingsHotkey()
    {
        _hotkeyUnavailable = !_openSettingsHotkey.TryBind(Handle, _previewPreferences.OpenSettingsKey);
        _toggleHotkeyUnavailable =
            !_toggleWatchModeHotkey.TryBind(Handle, _previewPreferences.WatchModeToggleKey);
        RefreshHotkeyCaption();
        if (_hotkeyUnavailable)
            AppendLog("用于打开高级设置的快捷键不可用，请在「全局快捷键」中更换组合。", LogLevel.Warning);
        if (_toggleHotkeyUnavailable)
            AppendLog("用于切换观看模式的快捷键不可用，请在「全局快捷键」中更换组合。", LogLevel.Warning);
    }

    /// <summary>开始录制指定快捷键；同一时刻只有一个入口接收按键。</summary>
    private void BeginHotkeyRecording(HotkeyTarget target)
    {
        _recordingTarget = target;
        (target == HotkeyTarget.OpenSettings ? _hotkeyRow : _toggleHotkeyRow)?.Focus();
        RefreshHotkeyCaption();
    }

    /// <summary>显示当前注册或录入状态，避免让失败的快捷键看起来已经可用。</summary>
    private void RefreshHotkeyCaption(string? warning = null)
    {
        RefreshHotkeyRow(_hotkeyRow, HotkeyTarget.OpenSettings,
            _previewPreferences.OpenSettingsKey, _hotkeyUnavailable, _childShortcutError, warning);
        RefreshHotkeyRow(_toggleHotkeyRow, HotkeyTarget.ToggleWatchMode,
            _previewPreferences.WatchModeToggleKey, _toggleHotkeyUnavailable, _toggleChildShortcutError, warning);
    }

    /// <summary>刷新单个快捷键行；提示和警告只挂在正在编辑的那一行上。</summary>
    private void RefreshHotkeyRow(SettingsActionRow? row, HotkeyTarget target, Keys keys, bool unavailable,
        string? childError, string? warning)
    {
        if (row is null) return;
        bool recording = _recordingTarget == target;
        string value = recording ? warning ?? "请按下新快捷键" : SettingsHotkey.Describe(keys);
        string hint = recording ? "按 Esc 取消，按 Delete 清除。"
            : "点击更改快捷键。按 Esc 取消，按 Delete 清除。";
        if (!recording && unavailable)
        {
            value += "（不可用）";
            hint = "当前组合无法注册，点击更换快捷键。";
        }
        else if (!recording && childError != null)
        {
            value += "（子会话不可用）";
            hint = childError;
        }

        bool showWarning = (recording && warning != null) || (!recording && (unavailable || childError != null));
        row.SetEditableValue(value, showWarning ? StatusErr : PaperFieldSurface.EditableInk, hint);
        _commandHints.SetToolTip(row, hint);
    }

    /// <summary>结束录入并恢复设置行标题，未被系统接受的组合不会写入偏好。</summary>
    private void EndHotkeyRecording()
    {
        _recordingTarget = HotkeyTarget.None;
        RefreshHotkeyCaption();
    }

    /// <summary>在系统导航键触发默认按钮之前收集组合。仅当用户正在录入时拦截。</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_recordingTarget == HotkeyTarget.None) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData is Keys.Escape or Keys.Tab or (Keys.Shift | Keys.Tab))
        {
            EndHotkeyRecording();
            return keyData == Keys.Escape || base.ProcessCmdKey(ref msg, keyData);
        }
        Keys key = keyData & Keys.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return true;
        Keys next = keyData == Keys.Delete ? Keys.None : keyData;
        if (next != Keys.None && !SettingsHotkey.IsAllowed(next))
        {
            RefreshHotkeyCaption("请用 Ctrl/Alt 组合或 F1–F11");
            return true;
        }

        HotkeyTarget target = _recordingTarget;
        Keys other = target == HotkeyTarget.OpenSettings
            ? _previewPreferences.WatchModeToggleKey
            : _previewPreferences.OpenSettingsKey;
        if (next != Keys.None && next == other)
        {
            RefreshHotkeyCaption("与另一个快捷键重复，请换一组");
            return true;
        }

        SettingsHotkey hotkey = target == HotkeyTarget.OpenSettings ? _openSettingsHotkey : _toggleWatchModeHotkey;
        if (!hotkey.TryBind(Handle, next))
        {
            RefreshHotkeyCaption("组合不可用，请换一组");
            return true;
        }

        if (target == HotkeyTarget.OpenSettings)
        {
            _hotkeyUnavailable = false;
            if (!_previewPreferences.SaveOpenSettingsKey(next))
                AppendLog("新的快捷键已生效，本次修改未能保存。", LogLevel.Warning);
        }
        else
        {
            _toggleHotkeyUnavailable = false;
            // 子会话注册在下一轮同步时按新组合重建，这里无需单独通知代理。
            if (!_previewPreferences.SaveWatchModeToggleKey(next))
                AppendLog("新的快捷键已生效，本次修改未能保存。", LogLevel.Warning);
        }

        EndHotkeyRecording();
        return true;
    }

    /// <summary>从普通最小化或已连接的后台预览唤回原窗口。模态确认期间不抢占对话框。</summary>
    private void OpenSettingsFromHotkey()
    {
        if (!Enabled || Disposing || IsDisposed || _confirmingClose) return;
        if (_recordingTarget != HotkeyTarget.None) { EndHotkeyRecording(); return; }
        if (_backgroundWindow is { IsDisposed: false }) _backgroundWindow.ReturnToPreview();
        if (WindowState == FormWindowState.Minimized) WindowState = _lastExpandedState;
        Activate();
        if (_settingsDrawer?.Visible == false) ToggleSettings(this, EventArgs.Empty);
    }

    /// <summary>在观看/控制模式之间切换。录入快捷键期间只结束录入，避免把 Esc 当成切换。</summary>
    private void ToggleWatchModeFromHotkey()
    {
        if (!Enabled || Disposing || IsDisposed || _confirmingClose) return;
        if (_recordingTarget != HotkeyTarget.None) { EndHotkeyRecording(); return; }
        if (_backgroundWindow is { IsDisposed: false }) _backgroundWindow.ReturnToPreview();
        if (WindowState == FormWindowState.Minimized) WindowState = _lastExpandedState;
        SetWatchMode(!_watchModeDesired);
    }
}
