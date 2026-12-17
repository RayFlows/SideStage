/*
 * 文件职责：在「远程连接与主桌面」里按应用排列恢复选项、权限提示和说明。
 * 生命周期：窗口启动时读取设置，进入子页时创建控件。返回总览只释放界面，保留本次连接的恢复进度。
 * 功能边界：Windows 会话通知和 UU 串流检查各自处理，任何一项读取失败都不影响另一项。
 */
using System.Security;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    /// <summary>在首次会话检查前读取两个开关。保存失败时，重新打开子页仍显示本次运行中的选择。</summary>
    private void ReadRemoteSettings()
    {
        try { _recoveryRequested = RecoveryPreferences.Read(_settingsKey); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            Shown += (_, _) => AppendLog("无法读取会话恢复设置，本次启动已关闭自动接回。", LogLevel.Warning);
        }
        try { _remotePreferences = RemoteControlPreferences.Read(_settingsKey); }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            Shown += (_, _) => AppendLog("无法读取 UU 远程设置，本次保持关闭。", LogLevel.Warning);
        }
    }

    /// <summary>按本次运行的状态建立设置页。会话轮询可以在页面关闭期间继续更新恢复目标。</summary>
    private void AddRemoteSettings(TableLayoutPanel options)
    {
        options.SuspendLayout();
        AddRecoverySettings(options);
        AddRemoteControlSettings(options);
        options.Disposed += (_, _) =>
        {
            _recoverParent = _keepUuMain = _autoRestoreUu = null;
            _recoveryWarning = _uuPrivilegeWarning = null;
            _restoreUu = null;
            _uuNote = null;
        };
        options.ResumeLayout(true);
    }

    /// <summary>应用图标与开关文字左对齐。右侧为权限和说明按钮独立留位，标题使用中间的剩余宽度。</summary>
    private PaperInfoButton AddRemoteHeading(TableLayoutPanel options, string name, RemoteAppIcon icon,
        string warningName, PaperInfoButton info)
    {
        var heading = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 1 };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        DrawerMetrics.Margin(heading, 0, options.Controls.Count == 0 ? 0 : SectionGap, 0, 6);
        var title = new SettingsCaption { Text = name, Font = _sectionFont, ForeColor = TextOnLight,
            Anchor = AnchorStyles.Left, AutoSize = true, Margin = Padding.Empty };
        var warning = PaperInfoButton.PrivilegeWarning(_drawerArrowFont, _labelFont, warningName, AdministratorPrivilegeHint);
        DrawerMetrics.Margin(warning, 0, 0, 0, 0);
        DrawerMetrics.Margin(info, 0, 0, 8, 0);
        heading.Controls.Add(icon, 0, 0);
        heading.Controls.Add(title, 1, 0);
        heading.Controls.Add(warning, 2, 0);
        heading.Controls.Add(info, 3, 0);
        options.Controls.Add(heading);
        return warning;
    }
}
