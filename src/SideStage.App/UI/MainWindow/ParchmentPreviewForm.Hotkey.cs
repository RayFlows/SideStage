/*
 * 文件职责：在设置侧栏录入全局快捷键，并将 Windows 热键消息交给同一个设置入口。
 * 交互约定：打开已存在的侧栏会保留当前页面与凭据草稿；取消录入不会更改原设置。
 */
using SideStage.Input;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private readonly SettingsHotkey _openSettingsHotkey = new();
    private SettingsActionRow? _hotkeyRow;
    private bool _recordHotkey;
    private bool _hotkeyUnavailable;

    /// <summary>把当前组合直接显示在操作行上，点击后在本行录入。离开此行立即取消录入。</summary>
    private void AddSettingsHotkey(TableLayoutPanel options)
    {
        options.Controls.Add(SectionHeading("全局快捷键"));
        SettingsList group = new();
        _hotkeyRow = new SettingsActionRow("打开高级设置", _bodyFont, (_, _) =>
        {
            _recordHotkey = true;
            _hotkeyRow!.Focus();
            RefreshHotkeyCaption();
        });
        _hotkeyRow.AccessibleName = "打开高级设置的快捷键";
        _hotkeyRow.LostFocus += (_, _) => EndHotkeyRecording();
        RefreshHotkeyCaption();
        group.AddRow(_hotkeyRow);
        options.Controls.Add(group);
    }

    /// <summary>每次创建窗口句柄时重新注册。发生冲突时保留用户偏好，并允许在设置中改键。</summary>
    private void RegisterSettingsHotkey()
    {
        _hotkeyUnavailable = !_openSettingsHotkey.TryBind(Handle, _previewPreferences.OpenSettingsKey);
        RefreshHotkeyCaption();
        if (_hotkeyUnavailable) AppendLog("用于打开高级设置的快捷键不可用，请在「全局快捷键」中更换组合。", LogLevel.Warning);
    }

    /// <summary>显示当前注册或录入状态，避免让失败的快捷键看起来已经可用。</summary>
    private void RefreshHotkeyCaption(string? warning = null)
    {
        if (_hotkeyRow == null) return;
        var chord = SettingsHotkey.Describe(_previewPreferences.OpenSettingsKey);
        string value = _recordHotkey ? warning ?? "请按下新快捷键" : chord;
        string hint = _recordHotkey ? "按 Esc 取消，按 Delete 清除。"
            : "点击更改快捷键。按 Esc 取消，按 Delete 清除。";
        if (!_recordHotkey && _hotkeyUnavailable)
        {
            value += "（不可用）";
            hint = "当前组合无法注册，点击更换快捷键。";
        }
        else if (!_recordHotkey && _childShortcut.Error != null)
        {
            value += "（子会话不可用）";
            hint = _childShortcut.Error;
        }
        bool showWarning = warning != null || (!_recordHotkey && (_hotkeyUnavailable || _childShortcut.Error != null));
        _hotkeyRow.SetEditableValue(value, showWarning ? StatusErr : PaperFieldSurface.EditableInk, hint);
        _commandHints.SetToolTip(_hotkeyRow, hint);
    }

    /// <summary>结束录入并恢复设置行标题，未被系统接受的组合不会写入偏好。</summary>
    private void EndHotkeyRecording()
    {
        _recordHotkey = false;
        RefreshHotkeyCaption();
    }

    /// <summary>在系统导航键触发默认按钮之前收集组合。仅当用户正在录入时拦截。</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_recordHotkey) return base.ProcessCmdKey(ref msg, keyData);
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
        if (!_openSettingsHotkey.TryBind(Handle, next))
        {
            RefreshHotkeyCaption("组合不可用，请换一组");
            return true;
        }
        _hotkeyUnavailable = false;
        if (!_previewPreferences.SaveOpenSettingsKey(next))
            AppendLog("新的快捷键已生效，本次修改未能保存。", LogLevel.Warning);
        EndHotkeyRecording();
        return true;
    }

    /// <summary>从普通最小化或已连接的后台预览唤回原窗口。模态确认期间不抢占对话框。</summary>
    private void OpenSettingsFromHotkey()
    {
        if (!Enabled || Disposing || IsDisposed || _confirmingClose) return;
        if (_recordHotkey) { EndHotkeyRecording(); return; }
        if (_backgroundWindow is { IsDisposed: false }) _backgroundWindow.ReturnToPreview();
        if (WindowState == FormWindowState.Minimized) WindowState = _lastExpandedState;
        Activate();
        if (_settingsDrawer?.Visible == false) ToggleSettings(this, EventArgs.Empty);
    }
}
