/*
 * 文件职责：在「远程连接与主桌面」里提供 ToDesk 的持续恢复选项，开启时确认可能中断任务。
 * 运行范围：只在本窗口已连接并核验子会话时观察。远控期间的桌面切换由 ToDesk 自己完成。
 */
using System.Security;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private const string ToDeskNote =
        $"从其他设备通过 ToDesk 连接本机时，ToDesk 每次都会连入子会话。" +
        $"开启后，{Program.DisplayName} 会在检测到这种情况时尝试将 ToDesk 切回主桌面，再重新连接当前子会话。" +
        "恢复过程中，其他设备上的远程画面可能短暂中断。";
    private static string ToDeskBrief =>
        $"ToDesk 每次都会连入子会话，开启后 {Program.DisplayName} 会尝试恢复主桌面。";
    private bool _toDeskRequested;
    private SettingsSwitch? _autoRestoreToDesk;
    private PaperInfoButton? _toDeskWarning;

    /// <summary>关闭设置页后，仍按当前窗口的权限和用户选择检查 ToDesk。</summary>
    internal bool ToDeskEnabled => _administrator == true && _toDeskRequested;

    /// <summary>远控每次新连都可能重新选择桌面。其他设备已在主桌面时保留现有连接。</summary>
    private void AddToDeskSettings(TableLayoutPanel options)
    {
        _toDeskWarning = AddRemoteHeading(options, "ToDesk", RemoteAppIcon.ToDesk(_drawerArrowFont),
            "ToDesk 权限提示", null);
        var list = new SettingsList();
        _autoRestoreToDesk = new SettingsSwitch("运行期间自动恢复（实验版）", _bodyFont,
            new PaperInfoButton(_drawerArrowFont, _labelFont, "ToDesk 运行期间自动恢复",
                ToDeskNote));
        list.AddRow(_autoRestoreToDesk);
        options.Controls.Add(list);
        options.Controls.Add(SettingsCaption.Footnote(ToDeskBrief, _labelFont));
        ApplyToDeskPrivilege(_administrator == true);
    }

    /// <summary>恢复保存的偏好时不弹确认窗，普通权限只限制本次运行。</summary>
    private void ApplyToDeskPrivilege(bool allowed)
    {
        if (_autoRestoreToDesk == null || _toDeskWarning == null) return;
        _autoRestoreToDesk.CheckedChanged -= ChangeToDeskPreference;
        _autoRestoreToDesk.Checked = allowed && _toDeskRequested;
        _autoRestoreToDesk.Enabled = allowed && !_remoteControl.Active;
        _autoRestoreToDesk.AccessibleDescription = allowed ? ToDeskNote : AdministratorPrivilegeHint;
        _toDeskWarning.Visible = !allowed;
        _autoRestoreToDesk.CheckedChanged += ChangeToDeskPreference;
    }

    /// <summary>只在打开开关时确认一次。取消后保持关闭，运行中无需在主桌面再次确认。</summary>
    private void ChangeToDeskPreference(object? sender, EventArgs e)
    {
        if (_autoRestoreToDesk == null) return;
        bool enable = _autoRestoreToDesk.Checked;
        if (_administrator != true || _remoteControl.Active ||
            (enable && !PaperDialog.Confirm(this, "开启 ToDesk 自动恢复？",
                $"每次 ToDesk 连入子会话时，{Program.DisplayName} 会暂时断开 RDP，等 ToDesk 切回主桌面后再尝试连回原来的子会话。\r\n\r\n" +
                "其他设备将能操作您的主桌面。子会话中的程序会保留，正在运行的脚本可能暂停。之后恢复时不会再次询问。", "开启")))
        {
            ApplyToDeskPrivilege(_administrator == true);
            return;
        }
        if (_administrator != true || _remoteControl.Active || IsDisposed)
        {
            ApplyToDeskPrivilege(_administrator == true);
            return;
        }
        _toDeskRequested = enable;
        _remoteControl.CancelToDeskCheck();
        try { ToDeskPreferences.Write(_settingsKey, enable); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            AppendLog("ToDesk 自动恢复设置在本次运行中已生效，但未能保存。", LogLevel.Warning);
        }
        AppendLog(enable ? "已开启 ToDesk 自动恢复，检测到远控连入子会话时将临时断开并重连。" : "已关闭 ToDesk 自动恢复。");
    }
}
