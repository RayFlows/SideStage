/*
 * 文件名称：SettingsInteractionCheck.cs
 * 文件职责：验收设置抽屉、日志完整性、齿轮交互、标题栏按钮与关闭确认。
 * 测试边界：用模拟连接状态驱动界面，注销操作由内存委托记录；不接触用户凭据或真实会话。
 */
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Sidetto.Core.Sessions;
using Sidetto.Windows.Platform.Windows;
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.App.FrameCheck;

internal static class SettingsInteractionCheck
{
    /// <summary>以独立的用户配置验收远程设置和连接说明。窗口内模拟不同权限，不操作真实远控。</summary>
    internal static int CheckUuSettings(string image)
    {
        var root = Directory.CreateTempSubdirectory("SideStage.UuCheck-");
        string key = $@"Software\Sidetto.FrameCheck\{root.Name}";
        try
        {
            using var client = new System.Net.Http.HttpClient();
            bool outside = false;
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(root.Name), root.FullName,
                pollSessions: false, sessionInspector: new Program.FirstUseSessions(), settingsKey: key,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null))
            {
                ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen,
                SettingsWorkArea = bounds => outside ? Rectangle.Inflate(bounds, 900, 100) : Program.RightEdge(bounds)
            };
            window.Show();
            var controls = Descendants(window).ToArray();
            window.DisplayPrivilegeCheck(true);
            Require(window.ParentRecoveryEnabled && !window.UuEnabled && !window.ToDeskEnabled && !controls.OfType<RemoteAppIcon>().Any(),
                "首次打开子页前，Windows 恢复默认开启，UU 和 ToDesk 恢复默认关闭");
            controls.OfType<Button>().Single(b => b.Text == "高级设置").PerformClick();
            Wait(300);
            var entry = controls.OfType<SettingsActionRow>().Single(b => b.Text == "远程连接与主桌面");
            var assistantEntry = controls.OfType<SettingsActionRow>().Single(b => b.Text == "子会话助手");
            var back = controls.OfType<Button>().Single(b => b.AccessibleName == "返回高级设置");
            var overview = controls.OfType<Panel>().Single(p => p.AutoScroll && p.Contains(entry));
            overview.ScrollControlIntoView(entry.Parent!);
            SaveUuView(overview, Path.ChangeExtension(image, "overview.png"));
            Require(assistantEntry.Parent == entry.Parent && assistantEntry.Top == entry.Bottom &&
                window.AssistantEnabled, "子会话助手默认启用，在 Sidetto 栏目单独列出");
            assistantEntry.PerformClick();
            Wait(100);
            var assistantPage = Descendants(window).ToArray();
            var startup = assistantPage.OfType<SettingsSwitch>().Single(b => b.Text == "启用子会话助手");
            var permission = assistantPage.OfType<SettingsSwitch>().Single(b => b.Text == "允许从子会话恢复主桌面");
            var assistantWarning = assistantPage.OfType<PaperInfoButton>().Single(b => b.AccessibleName == "子会话助手权限提示");
            Require(startup.Checked && startup.Enabled && permission.Checked && permission.Enabled &&
                !assistantPage.OfType<SettingsActionRow>().Single(b => b.Text == "展开助手").Visible,
                "默认启用助手和手动恢复，未连接时隐藏展开入口");
            permission.Checked = false;
            Require(!window.AssistantAllowed && AssistantPreferences.Read(key) == new AssistantPreferences(true, false),
                "可单独关闭手动恢复并保留助手");
            permission.Checked = true;
            Require(window.AssistantAllowed && !window.UuEnabled && !window.ToDeskEnabled &&
                AssistantPreferences.Read(key) == new AssistantPreferences(true, true), "助手的选择独立保存，不开启远控自动恢复");
            SaveUuView(back.Parent!.Parent!.Parent!, Path.ChangeExtension(image, "assistant.png"));
            foreach (bool? privilege in new bool?[] { false, null })
            {
                window.DisplayPrivilegeCheck(privilege);
                Require(startup.Checked && startup.Enabled && !permission.Checked && !permission.Enabled &&
                    assistantWarning.Visible && !window.AssistantAllowed &&
                    AssistantPreferences.Read(key).AllowRestore, "权限不足时保留助手和原有偏好，关闭恢复操作");
            }
            window.DisplayPrivilegeCheck(true);
            Require(permission.Checked && !assistantWarning.Visible, "恢复管理员权限后沿用已保存的选择");
            startup.Checked = false;
            Require(!window.AssistantEnabled && !permission.Enabled && !window.AssistantAllowed &&
                AssistantPreferences.Read(key) == new AssistantPreferences(false, true), "关闭助手同时停用操作，单独保留用户偏好");
            back.PerformClick();
            Require(startup.IsDisposed && permission.IsDisposed, "离开助手设置释放本次页面");
            assistantEntry.PerformClick();
            var reentered = Descendants(window).OfType<SettingsSwitch>().Single(b => b.Text == "启用子会话助手");
            Require(!reentered.Checked, "再次进入助手页保留上次关闭的选择");
            reentered.Checked = true;
            Require(window.AssistantAllowed, "重新开启助手后保留已允许的操作");
            back.PerformClick();
            entry.PerformClick();
            controls = Descendants(window).ToArray();
            var keep = controls.OfType<SettingsSwitch>().Single(b => b.Text == "保持 UU 远程连接主桌面");
            var auto = controls.OfType<SettingsSwitch>().Single(b => b.Text == "运行期间自动恢复");
            var toDesk = controls.OfType<SettingsSwitch>().Single(b => b.Text == "运行期间自动恢复（实验版）");
            Require(!controls.OfType<SettingsSwitch>().Any(s => s.Text.Contains("助手") || s.Text.Contains("允许从子会话")),
                "远控设置不再重复展示助手选项");
            var manual = controls.OfType<SettingsActionRow>().Single(b => b.Text == "恢复主桌面串流…");
            var warning = controls.OfType<PaperInfoButton>().Single(b => b.AccessibleName == "UU 远程权限提示");
            var keepNote = RemoteNoteBelow(keep.Parent!);
            var autoNote = RemoteNoteBelow(auto.Parent!);
            var keepHelp = keep.Controls.OfType<PaperInfoButton>().Single();
            var autoHelp = auto.Controls.OfType<PaperInfoButton>().Single();
            var toDeskHelp = toDesk.Controls.OfType<PaperInfoButton>().Single();
            var viewport = controls.OfType<Panel>().Single(p => p.AutoScroll && p.Contains(keep));
            var drawer = back.Parent!.Parent!.Parent!;
            Wait(100);
            Require(keep.Enabled && !keep.Checked && auto.Visible && !auto.Enabled && !auto.Checked && !manual.Visible &&
                keepNote.Text.Contains("连接子会话时") && !keepNote.Text.Contains("脚本") && autoNote.Text.Contains("自动") &&
                keepHelp.AccessibleDescription!.Contains("重启或更新") && autoHelp.AccessibleDescription!.Contains("重新连接") &&
                keep.AccessibleDescription == keepHelp.AccessibleDescription && auto.AccessibleDescription == autoHelp.AccessibleDescription,
                "首次打开时 UU 自动恢复禁用，连接时机和重连说明分别放在两个开关旁");
            SaveUuView(drawer, Path.ChangeExtension(image, "initial.png"));
            var toDeskNote = RemoteNoteBelow(toDesk.Parent!);
            Require(toDesk.Enabled && !toDesk.Checked && toDeskNote.Text.Contains("每次") &&
                toDeskNote.Text.Contains("主桌面") && toDeskHelp.AccessibleDescription!.Contains("其他设备") &&
                toDesk.AccessibleDescription == toDeskHelp.AccessibleDescription,
                "UU 关闭时可以单独启用 ToDesk，说明自动切回主桌面的影响");
            Require(new[] { keepHelp, autoHelp, toDeskHelp }.All(b => b.Visible && !b.AccessibleDescription!.Contains("手机")) &&
                controls.OfType<SettingsCaption>().All(c => !c.Text.Contains("手机")), "远控说明适用于其他设备");
            foreach (bool accept in new[] { false, true })
            {
                outside = accept;
                window.Left += outside ? -1 : 1;
                Wait(100);
                viewport.ScrollControlIntoView(toDesk);
                if (toDesk.FindForm() is SettingsWing wing) wing.Activate();
                Require((toDesk.FindForm() is SettingsWing) == outside && PaperDialog.FindDialogOwner(toDesk) == window,
                    "内外侧栏均以主窗为弹窗定位依据");
                bool warned = false;
                Rectangle bounds = default;
                window.BeginInvoke(() =>
                {
                    var dialog = Application.OpenForms.OfType<PaperDialog>().Single();
                    var body = string.Join(" ", Descendants(dialog).Select(c => c.Text));
                    bounds = dialog.Bounds;
                    warned = body.Contains("其他设备将能操作您的主桌面") && body.Contains("脚本可能暂停") &&
                        !body.Contains("请保持") && dialog.AcceptButton == dialog.CancelButton && dialog.Owner == window;
                    SaveUuView(dialog.Controls[0], Path.ChangeExtension(image, "todesk-confirm.png"));
                    Descendants(dialog).OfType<Button>().Single(b => b.Text == (accept ? "开启" : "取消")).PerformClick();
                });
                toDesk.Checked = true;
                Require(Math.Abs(bounds.Left + bounds.Right - window.Left - window.Right) <= 4 &&
                    Math.Abs(bounds.Top + bounds.Bottom - window.Top - window.Bottom) <= 4,
                    $"{(outside ? "外" : "内")}侧栏的 ToDesk 确认窗在主窗居中，主窗 {window.Bounds}，弹窗 {bounds}");
                Require(warned && toDesk.Checked == accept && ToDeskPreferences.Read(key) == accept &&
                    window.ToDeskEnabled == accept && !window.UuEnabled, "确认后才保存 ToDesk 自动恢复，取消不生效");
            }
            outside = false;
            window.Left++;
            Wait(100);
            keep.Checked = true;
            Wait(60);
            Require(auto.Visible && !auto.Checked && auto.Enabled && keepHelp.AccessibleDescription!.Contains("提醒您") && !manual.Visible &&
                RemoteControlPreferences.Read(key) == new RemoteControlPreferences(true, false),
                "只开启第一项时，使用期间默认先询问");
            viewport.ScrollControlIntoView(autoNote);
            Wait(60);
            SaveUuView(drawer, image);
            auto.Checked = true;
            Wait(60);
            Require(auto.Checked && autoHelp.AccessibleDescription!.Contains("暂时断开并重新连接") &&
                auto.AccessibleDescription == autoHelp.AccessibleDescription &&
                RemoteControlPreferences.Read(key) == new RemoteControlPreferences(true, true),
                "开启运行期间自动恢复后，说明重连对子会话中脚本的影响");
            SaveUuView(drawer, Path.ChangeExtension(image, "automatic.png"));
            foreach (bool? privilege in new bool?[] { false, null })
            {
                window.DisplayPrivilegeCheck(privilege);
                Require(!keep.Enabled && !keep.Checked && warning.Visible && auto.Visible && !auto.Enabled && !auto.Checked &&
                    keep.AccessibleDescription == "未获取管理员权限，无法启用" &&
                    auto.AccessibleDescription == keep.AccessibleDescription &&
                    !toDesk.Enabled && !toDesk.Checked && !window.ToDeskEnabled && ToDeskPreferences.Read(key) &&
                    RemoteControlPreferences.Read(key) == new RemoteControlPreferences(true, true),
                    "普通权限和权限未知时显示三角提示，并保留已保存的选择");
            }
            CheckRemoteHeadings(controls, window.DeviceDpi);
            SaveUuView(drawer, Path.ChangeExtension(image, "standard.png"));
            var lastGuide = controls.OfType<SettingsCaption>().Single(c => c.Text.StartsWith("向日葵连接的是"));
            viewport.ScrollControlIntoView(lastGuide);
            Wait(80);
            SaveUuView(drawer, Path.ChangeExtension(image, "guides.png"));
            window.DisplayPrivilegeCheck(true);
            Require(keep.Checked && auto.Checked && toDesk.Checked && !warning.Visible, "恢复权限后沿用原有选择");
            SaveUuView(drawer, Path.ChangeExtension(image, "todesk.png"));
            keep.Checked = false;
            Require(auto.Visible && !auto.Enabled && !auto.Checked && autoNote.Visible &&
                RemoteControlPreferences.Read(key) == default && window.ToDeskEnabled, "关闭 UU 后撤销自动恢复，保留 ToDesk 选择");
            keep.Checked = true;
            Require(auto.Enabled && !auto.Checked && !RemoteControlPreferences.Read(key).Automatic, "重新开启后由用户单独允许自动恢复");
            var recovery = controls.OfType<SettingsSwitch>().Single(s => s.Text == "远程断开后接回主桌面");
            recovery.Checked = false;
            back.PerformClick();
            Require(keep.IsDisposed && recovery.IsDisposed && lastGuide.IsDisposed && window.UuEnabled && !window.ParentRecoveryEnabled,
                "返回后释放开关，两项功能继续遵循各自的选择");
            window.DisplayPrivilegeCheck(false);
            Require(!window.UuEnabled && !window.ToDeskEnabled && !window.ParentRecoveryEnabled, "子页关闭期间也会响应权限变化");
            window.DisplayPrivilegeCheck(true);
            entry.PerformClick();
            var rows = Descendants(window).OfType<SettingsSwitch>().Where(s => s.Visible).ToArray();
            Require(rows.Single(s => s.Text == "保持 UU 远程连接主桌面").Checked &&
                rows.Single(s => s.Text == "运行期间自动恢复") is { Checked: false, Enabled: true } &&
                rows.Single(s => s.Text == "运行期间自动恢复（实验版）").Checked &&
                !rows.Single(s => s.Text == "远程断开后接回主桌面").Checked, "重新进入子页显示退出时的选择");
            window.Dispose();
            using var reopened = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(root.Name), root.FullName,
                pollSessions: false, sessionInspector: new Program.FirstUseSessions(), settingsKey: key,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null));
            reopened.DisplayPrivilegeCheck(true);
            Require(reopened.AssistantEnabled && reopened.AssistantAllowed, "重启后自动读取助手偏好");
            Require(reopened.UuEnabled && reopened.ToDeskEnabled && !reopened.ParentRecoveryEnabled, "重启后无需打开设置即可沿用三项偏好");
            return 0;
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            root.Delete(true);
        }
    }

    /// <summary>按页面顺序核对说明的归属和行高，避免某个缩放比例下只显示前几行。</summary>
    private static SettingsCaption RemoteNoteBelow(Control group)
    {
        var table = (TableLayoutPanel)group.Parent!;
        int row = table.GetPositionFromControl(group).Row;
        var note = table.GetControlFromPosition(0, row + 1) as SettingsCaption
            ?? throw new InvalidOperationException("远程设置缺少对应的说明。");
        using var graphics = note.CreateGraphics();
        int required = TextRenderer.MeasureText(graphics, note.Text, note.Font, new Size(note.Width, int.MaxValue),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height;
        Require(note.Visible && note.Top >= group.Bottom && required <= note.Height,
            $"{group.DeviceDpi} DPI「{note.Text}」完整显示，需要 {required}px，实际 {note.Height}px");
        return note;
    }

    /// <summary>在普通权限下核对每个应用的图标、标题、开关和分组说明。</summary>
    internal static void CheckRemoteHeadings(Control[] controls, int dpi)
    {
        var icons = controls.OfType<RemoteAppIcon>().OrderBy(c => c.Parent!.Top).ToArray();
        string[] names = ["Windows 远程桌面（RDP）", "UU 远程", "ToDesk", "向日葵"];
        Require(icons.All(c => c.Visible) && icons.Select(c => c.Parent!.Controls.OfType<SettingsCaption>().Single().Text)
            .SequenceEqual(names), "四款远控应用分栏显示，顺序和图标正确");
        foreach (var icon in icons)
        {
            var heading = icon.Parent!;
            var caption = heading.Controls.OfType<SettingsCaption>().Single();
            var hints = heading.Controls.OfType<PaperInfoButton>().OrderBy(b => b.Left).ToArray();
            bool guide = caption.Text == "向日葵";
            int hintCount = guide ? 0 : caption.Text == names[0] ? 2 : 1;
            Require(hints.Length == hintCount && hints.All(b => b.Visible && b.Enabled),
                $"「{caption.Text}」连接说明可用，只有受限的功能显示权限提示");
            using var graphics = caption.CreateGraphics();
            int required = TextRenderer.MeasureText(graphics, caption.Text, caption.Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            int side = (int)Math.Round(20 * dpi / 96d);
            Require(icon.Size == new Size(side, side) && caption.Width >= required &&
                icon.Right < caption.Left && caption.Right <= (hints.FirstOrDefault()?.Left ?? heading.Width) &&
                (hints.Length < 2 || hints[0].Right <= hints[1].Left) && hints.All(b => b.Right <= heading.Width) &&
                Math.Abs(icon.Top + icon.Bottom - caption.Top - caption.Bottom) <= 1,
                $"{dpi} DPI「{caption.Text}」图标 {icon.Size}、标题 {caption.Bounds}（文字宽 {required}）和提示互不遮挡");
            if (guide) Require(RemoteNoteBelow(heading).Text.Contains("主桌面"), $"「{caption.Text}」说明连接到哪个桌面");
        }
        var page = icons[0].Parent!.Parent!;
        var rows = Descendants(page).OfType<SettingsSwitch>().ToArray();
        Require(rows.Length == 4 && rows.All(s => s.Visible && !s.Enabled),
            "普通权限下四个远控开关均可见且禁用");
        foreach (var row in rows)
        {
            using var graphics = row.CreateGraphics();
            int width = TextRenderer.MeasureText(graphics, row.Text, row.Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            var content = PaperFieldSurface.Content(row);
            var info = row.Controls.OfType<PaperInfoButton>().SingleOrDefault();
            int right = content.Right - row.LogicalToDeviceUnits(44);
            Require(content.Left + width <= (info?.Left ?? right) && (info == null || info.Right <= right),
                $"{dpi} DPI「{row.Text}」完整显示，滑块、说明图标与文字分开");
            RemoteNoteBelow(row.Parent!);
        }
    }

    /// <summary>只截取验收窗口自己的设置区域，不采集其他应用的画面。</summary>
    private static void SaveUuView(Control viewport, string path)
    {
        using var image = new Bitmap(viewport.Width, viewport.Height);
        viewport.DrawToBitmap(image, viewport.ClientRectangle);
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>在真实窗口中核对侧栏首次展开时的诊断、RDP 回调顺序和磁盘记录。仅模拟回调，不登录系统。</summary>
    internal static int CheckRdpActivityLog()
    {
        var root = Directory.CreateTempSubdirectory("SideStage.ActivityCheck-");
        string key = $@"Software\Sidetto.FrameCheck\{root.Name}";
        try
        {
            using var client = new System.Net.Http.HttpClient();
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(root.Name), root.FullName,
                pollSessions: false, sessionInspector: new Program.FirstUseSessions(), settingsKey: key,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null));
            window.Show();
            Wait(150);
            var controls = Descendants(window).ToArray();
            var log = controls.OfType<ActivityLogView>().Single();
            var preview = controls.OfType<ChildSessionPreviewControl>().Single();
            // 在侧栏折叠期间模拟登录被拒后成功重试，窗口必须保存两次轮询间的完整过程。
            foreach (var (callback, args) in new (string, object[])[]
            {
                ("OnConnected", []), ("OnLogonNotice", [0]), ("OnLogonNotice", [0]),
                ("OnLogonNotice", [-2]), ("OnLoginComplete", []), ("OnRemoteDisconnect", [1]),
            })
                typeof(ChildSessionPreviewControl).GetMethod(callback, System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)!.Invoke(preview, args);
            controls.OfType<Button>().Single(b => b.Text == "高级设置").PerformClick();
            Wait(150);
            string[] lines = File.ReadAllLines(root.GetFiles("preview-*.log").Single().FullName);
            Require(log.Lines.Where(s => s.Length > 0).SequenceEqual(lines), "侧栏与磁盘日志逐行一致");
            Require(lines.Count(s => s.Contains("未接受登录凭据")) == 1 &&
                lines[^1].Contains("INFO  RDP 已确认本地断开"), "凭据被拒只报一次并保留之后的断开结果");
            int index = log.Text.LastIndexOf("本地断开", StringComparison.Ordinal);
            Point last = log.GetPositionFromCharIndex(index);
            Require(log.Visible && log.ClientRectangle.Contains(last), $"展开侧栏后可见最后一次断开的说明（{last}，客户区 {log.ClientRectangle}）");
            return 0;
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            root.Delete(true);
        }
    }

    /// <summary>验证通用确认的默认键、取消与显式提交，以及真实任务选择窗的结果。仅传入虚构任务，不修改系统。</summary>
    internal static int CheckPaperDialogs(string image)
    {
        using var owner = new Form { StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false };
        owner.Show();
        foreach (string action in new[] { "Enter", "Escape", "关闭", "注销并关闭", "修复", "错误" })
        {
            Exception? failure = null;
            owner.BeginInvoke(() =>
            {
                var dialog = Application.OpenForms.OfType<PaperDialog>().Single();
                try
                {
                    var controls = Descendants(dialog).ToArray();
                    if (action == "Enter")
                    {
                        var content = dialog.Controls[0];
                        using var shot = new Bitmap(content.Width, content.Height);
                        content.DrawToBitmap(shot, content.ClientRectangle);
                        shot.Save(image, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    if (action is "Enter" or "Escape")
                    {
                        var key = action == "Enter" ? Keys.Enter : Keys.Escape;
                        var message = Message.Create(dialog.Handle, 0x0100, (nint)key, 0);
                        Require(dialog.PreProcessMessage(ref message), "确认窗响应键盘操作");
                    }
                    else if (action == "关闭") dialog.Close();
                    else if (action == "修复")
                    {
                        var list = controls.OfType<CheckedListBox>().Single();
                        Require(list.CheckedItems.Count == 0, "修复任务默认全部未选");
                        list.SetItemChecked(1, true);
                        controls.OfType<Button>().Single(b => b.Text == "应用所选").PerformClick();
                    }
                    else if (action == "错误")
                    {
                        var text = controls.OfType<PaperTextView>().Single();
                        Require(text.ReadOnly && text.ScrollBars == RichTextBoxScrollBars.None &&
                            text.Parent is PaperTextFrame && text.Text.Contains("最后一行"),
                            "超长错误完整保留，可滚动和复制");
                        controls.OfType<Button>().Single(b => b.Text == "确定").PerformClick();
                    }
                    else controls.OfType<Button>().Single(b => b.Text == action).PerformClick();
                }
                catch (Exception ex) { failure = ex; }
                finally { if (dialog.DialogResult == DialogResult.None) dialog.Close(); }
            });

            if (action == "修复")
            {
                var repairs = new[] { "测试一", "测试二" }.Select(name =>
                    new StartupRuleBatch.Repair(new StartupEntry("Task", name, "验收"), "旧账户", "新账户")).ToList();
                var chosen = ParchmentPreviewForm.ConfirmStartupRepairs(owner, repairs);
                Require(chosen.SetEquals([repairs[1]]), "应用所选仅返回已勾选任务");
            }
            else if (action == "错误")
                PaperDialog.Tell(owner, "无法连接子会话", string.Join("\n", Enumerable.Repeat("测试诊断", 30)) + "\n最后一行", error: true);
            else
                Require(PaperDialog.Confirm(owner, "关闭 SideStage", "注销子会话 3 并关闭窗口？\r\n\r\n子会话中的程序将全部结束，未保存的工作会丢失。",
                    "注销并关闭") == (action == "注销并关闭"), $"关闭确认响应 {action}");
            if (failure != null) throw new InvalidOperationException("纸面弹窗验收失败。", failure);
        }
        return 0;
    }

    /// <summary>打开实际模态弹窗，截取客户区并验证回车、直接连接、Esc 和标题栏关闭的结果。全程使用临时窗口。</summary>
    internal static int CheckCredentialReminder(string image)
    {
        using var owner = new Form { StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false };
        owner.Show();
        foreach (var action in new[] { "Enter", "直接连接", "Escape", "关闭" })
        {
            Exception? failure = null;
            owner.BeginInvoke(() =>
            {
                var dialog = Application.OpenForms.OfType<CredentialReminderDialog>().Single();
                try
                {
                    var check = Descendants(dialog).OfType<CheckBox>().Single();
                    var buttons = Descendants(dialog).OfType<PaperCommandButton>().ToArray();
                    Require(!check.Checked && buttons.Length == 3, "提醒默认未勾选，显示三个操作");
                    if (action == "Enter")
                    {
                        var content = dialog.Controls[0];
                        using var shot = new Bitmap(content.Width, content.Height);
                        content.DrawToBitmap(shot, content.ClientRectangle);
                        shot.Save(image, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    else check.Checked = true;
                    if (action is "Enter" or "Escape")
                    {
                        var key = action == "Enter" ? Keys.Enter : Keys.Escape;
                        var message = Message.Create(dialog.Handle, 0x0100, (nint)key, 0);
                        Require(dialog.PreProcessMessage(ref message), "窗体响应默认键或取消键");
                    }
                    else if (action == "直接连接") buttons.Single(b => b.Text == action).PerformClick();
                    else dialog.Close();
                }
                catch (Exception ex) { failure = ex; }
                finally { if (dialog.DialogResult == DialogResult.None) dialog.Close(); }
            });
            var answer = CredentialReminderDialog.Ask(owner);
            if (failure != null) throw new InvalidOperationException("登录提醒验收失败。", failure);
            var expected = action switch { "Enter" => CredentialChoice.Configure, "直接连接" => CredentialChoice.Direct, _ => CredentialChoice.Cancel };
            Require(answer == (expected, action != "Enter"), $"登录提醒响应 {action}");
        }
        return 0;
    }

    /// <summary>滚轮不会改变键盘焦点。第一次按下鼠标时，窗口先激活，再把按键送到原来的屏幕位置。</summary>
    private static void CheckFirstRemoteClick(ParchmentPreviewForm window, Control[] controls, Button back)
    {
        var entry = controls.OfType<SettingsActionRow>().Single(b => b.Text == "远程连接与主桌面");
        var scroll = controls.OfType<Panel>().Single(p => p.AutoScroll && p.Contains(entry));
        var host = entry.FindForm()!;
        using var other = host == window ? new Form { ShowInTaskbar = false, Size = new Size(100, 80) } : null;
        if (other != null) other.Show();
        else window.Activate();
        scroll.AutoScrollPosition = new(0, scroll.DisplayRectangle.Height);
        var bottom = scroll.AutoScrollPosition;
        var center = entry.PointToScreen(new Point(entry.Width / 2, entry.Height / 2));
        var viewport = scroll.RectangleToScreen(scroll.ClientRectangle);
        Require(!host.ContainsFocus && bottom.Y < 0 && viewport.Contains(center) &&
            host.ActiveControl is { } previous && scroll.Contains(previous) &&
            !viewport.IntersectsWith(previous.RectangleToScreen(previous.ClientRectangle)),
            "滚动到底部时，窗口尚未激活，键盘焦点仍在视口上方");
        host.Activate();
        var group = entry.Parent!;
        Require(scroll.AutoScrollPosition == bottom && group.GetChildAtPoint(group.PointToClient(center)) == entry &&
            host.ActiveControl is { } current && viewport.Contains(current.RectangleToScreen(current.ClientRectangle)),
            $"激活{(host == window ? "内" : "外")}侧栏后入口仍在原处，滚动位置从 {bottom.Y} 到 {scroll.AutoScrollPosition.Y}");
        // 只向刚才命中的按钮发 BM_CLICK，不依赖测试窗口是否被其他应用遮挡。
        SendMessage(entry.Handle, 0x00F5, 0, 0);
        Wait(100);
        Require(back.Visible && !entry.Visible, "第一次点击进入远程设置");
        back.PerformClick();
        Wait(100);
        Require(entry.Focused && scroll.AutoScrollPosition == bottom, "返回后仍在底部");
        (other ?? window).Activate();
        host.Activate();
        Require(entry.Focused && scroll.AutoScrollPosition == bottom, "重新激活时保留原本可见的焦点和滚动位置");
    }

    /// <summary>在最小窗口中检查各子页、列表重建、内外换边和收起再展开。全部启动项均来自临时清单。</summary>
    internal static int CheckDrawerMemory()
    {
        var root = Directory.CreateTempSubdirectory("SideStage.DrawerMemory-");
        string key = $@"Software\Sidetto.FrameCheck\{root.Name}";
        try
        {
            var inventory = new StartupInventory(Path.Combine(root.FullName, "StartupInventory"));
            var items = Enumerable.Range(1, 24).Select(i => new StartupEntry("Run", $"测试项 {i:D2}", "验收",
                ReadOnlyReason: i > 20 ? "测试只读" : null)).ToArray();
            inventory.Remember(new(StartupInventory.Schema, DateTimeOffset.Now, items, []), items);
            using var client = new System.Net.Http.HttpClient();
            bool outside = false;
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(root.Name), root.FullName,
                pollSessions: false, sessionInspector: new Program.FirstUseSessions(), settingsKey: key, startupInventory: inventory,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null))
            {
                SettingsWorkArea = bounds => outside ? Rectangle.Inflate(bounds, 900, 100) : Program.RightEdge(bounds)
            };
            window.Size = window.MinimumSize;
            window.Show();
            window.DisplayPrivilegeCheck(true);
            var controls = Descendants(window).ToArray();
            var open = controls.OfType<Button>().Single(b => b.Text == "高级设置");
            var back = controls.OfType<Button>().Single(b => b.AccessibleName == "返回高级设置");
            var tab = controls.OfType<DrawerCollapseTab>().Single();
            open.PerformClick();
            Wait(300);
            CheckFirstRemoteClick(window, controls, back);
            var decoration = controls.OfType<Button>().Single(b => b.Text == "装饰");
            var scroll = controls.OfType<Panel>().Single(p => p.AutoScroll && p.Contains(decoration));
            foreach (string title in new[] { "装饰", "子会话助手", "远程连接与主桌面", "全局快捷键设置", "登录凭据", "子会话启动项" })
            {
                var entry = controls.OfType<Button>().Single(b => b.Text == title);
                entry.Focus();
                // 把入口放在视口中部，防止只把焦点滚到边缘也通过验收。
                int y = scroll.PointToClient(entry.PointToScreen(Point.Empty)).Y - scroll.AutoScrollPosition.Y;
                scroll.AutoScrollPosition = new(0, Math.Max(1, y - scroll.ClientSize.Height / 2));
                var before = scroll.AutoScrollPosition;
                Require(before.Y < 0 && scroll.ClientRectangle.Contains(scroll.PointToClient(entry.PointToScreen(Point.Empty))),
                    $"滚动至「{title}」入口");
                entry.PerformClick();
                Wait(100);
                Require(back.Visible && !entry.Visible, $"进入「{title}」");
                if (title == "子会话启动项")
                {
                    var readOnly = Descendants(window).OfType<Button>().Single(b => b.Text.StartsWith("查看只读项目"));
                    var list = Descendants(window).OfType<Panel>().Single(p => p.AutoScroll && p.Contains(readOnly));
                    readOnly.Focus();
                    list.AutoScrollPosition = new(0, list.DisplayRectangle.Height);
                    var end = list.AutoScrollPosition;
                    readOnly.PerformClick();
                    Wait(100);
                    Require(end.Y < 0 && list.AutoScrollPosition == end, "展开只读项目后清单保持原位");
                    back.PerformClick();
                    entry.PerformClick();
                    Wait(100);
                    var expanded = Descendants(window).OfType<Button>().Single(b => b.Text == "收起只读项目");
                    var reopened = Descendants(window).OfType<Panel>().Single(p => p.AutoScroll && p.Contains(expanded));
                    Require(reopened.AutoScrollPosition == end, "重新进入启动项页保留列表位置和展开状态");
                }
                back.PerformClick();
                Wait(160);
                Require(entry.Focused && scroll.AutoScrollPosition == before,
                    $"「{title}」返回后恢复焦点和位置，离开前 {before.Y}，返回后 {scroll.AutoScrollPosition.Y}");
            }
            scroll.AutoScrollPosition = new(0, scroll.DisplayRectangle.Height / 3);
            var saved = scroll.AutoScrollPosition;
            tab.PerformClick();
            Wait(300);
            open.PerformClick();
            Wait(300);
            Require(saved.Y < 0 && scroll.AutoScrollPosition == saved, "收起并重新展开总览后保留位置");
            Require(window.ActiveControl is { } focus && scroll.Contains(focus) &&
                scroll.RectangleToScreen(scroll.ClientRectangle).Contains(focus.RectangleToScreen(focus.ClientRectangle)),
                "重新打开时键盘焦点位于可见设置行");
            foreach (bool moveOut in new[] { true, false })
            {
                outside = moveOut;
                window.Left += moveOut ? -1 : 1;
                Wait(160);
                Require((scroll.FindForm() is SettingsWing) == outside && scroll.AutoScrollPosition == saved,
                    $"切换到{(outside ? "外" : "内")}侧栏后保留位置");
                if (scroll.FindForm() is SettingsWing wing)
                {
                    wing.Activate();
                    controls.OfType<PaperComboBox>().Single(c => c.AccessibleName == "远端分辨率").Focus();
                    CheckFirstRemoteClick(window, controls, back);
                    decoration.Focus();
                    scroll.AutoScrollPosition = new(0, scroll.DisplayRectangle.Height);
                    var bottom = scroll.AutoScrollPosition;
                    decoration.PerformClick();
                    Wait(100);
                    back.PerformClick();
                    Wait(160);
                    Require(bottom.Y < 0 && decoration.Focused && scroll.AutoScrollPosition == bottom,
                        "外侧栏从装饰返回后仍在底部");
                    scroll.AutoScrollPosition = new(-saved.X, -saved.Y);
                    wing.Close();
                    Wait(350);
                    open.PerformClick();
                    Wait(350);
                    Require(wing.Visible && scroll.AutoScrollPosition == saved, "外侧栏收起后再打开保留原位置");
                }
            }
            scroll.ScrollControlIntoView(decoration);
            decoration.Focus();
            saved = scroll.AutoScrollPosition;
            decoration.PerformClick();
            tab.PerformClick();
            Wait(300);
            open.PerformClick();
            Wait(300);
            Require(!back.Visible && decoration.Visible && scroll.AutoScrollPosition == saved,
                "从装饰页直接收起，重新打开后仍在原入口附近");

            // 在较高的窗口从底部进入，缩小后原滚动距离可能把已聚焦的按钮留在视口之外。
            window.Height += window.LogicalToDeviceUnits(300);
            Wait(150);
            decoration.Focus();
            scroll.AutoScrollPosition = new(0, scroll.DisplayRectangle.Height);
            decoration.PerformClick();
            window.Size = window.MinimumSize;
            Wait(150);
            back.PerformClick();
            Wait(160);
            Require(decoration.Focused && scroll.RectangleToScreen(scroll.ClientRectangle)
                .Contains(decoration.RectangleToScreen(decoration.ClientRectangle)),
                "在装饰页缩小窗口，再返回时入口和键盘焦点仍可见");

            // 首页可以绕过总览直接打开凭据页，此时此前浏览的位置可能远离凭据入口。
            scroll.AutoScrollPosition = new(0, scroll.DisplayRectangle.Height);
            saved = scroll.AutoScrollPosition;
            tab.PerformClick();
            Wait(300);
            controls.OfType<Button>().Single(b => b.Text == "配置登录凭据").PerformClick();
            Wait(100);
            Require(back.Visible && Descendants(window).OfType<InlineCredentialEditor>().Any(c => c.Visible),
                "从首页直接进入登录凭据页");
            back.PerformClick();
            Wait(160);
            Require(scroll.AutoScrollPosition == saved && window.ActiveControl is { } current && scroll.Contains(current) &&
                scroll.RectangleToScreen(scroll.ClientRectangle).Contains(current.RectangleToScreen(current.ClientRectangle)),
                "从首页凭据页返回后保留总览位置，焦点位于可见行");
            return 0;
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            root.Delete(true);
        }
    }

    /// <summary>从高级设置修改画面与声音，原窗口仍打开时再创建两个入口，验证偏好已保存并用于实际预览。</summary>
    internal static int CheckPreviewPreferences()
    {
        string id = Guid.NewGuid().ToString("N");
        string key = $@"Software\Sidetto.FrameCheck\{id}";
        string directory = Path.Combine(Path.GetTempPath(), "Sidetto.FrameCheck", id);
        var vault = new WindowsChildSessionCredentialStore($"Sidetto.FrameCheck.{id}");
        var sessions = new Program.FirstUseSessions();
        try
        {
            using var client = new System.Net.Http.HttpClient();
            using var original = new ParchmentPreviewForm(vault, directory, sessionInspector: sessions, settingsKey: key,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null)) { SettingsWorkArea = Program.RightEdge };
            original.Show();
            var controls = Descendants(original).ToArray();
            controls.OfType<Button>().Single(b => b.Text == "高级设置").PerformClick();
            Wait(350);
            var resolution = controls.OfType<PaperComboBox>().Single(c => c.AccessibleName == "远端分辨率");
            var scaling = controls.OfType<PaperComboBox>().Single(c => c.AccessibleName == "画面缩放");
            var width = controls.OfType<TextBox>().Single(c => c.AccessibleName == "宽度");
            var aspect = controls.OfType<CheckBox>().Single(c => c.Text == "保持宽高比");
            var preview = controls.OfType<ChildSessionPreviewPanel>().Single();
            CheckListSelection(resolution, resolution.Items.Count - 1, confirmed =>
                width.Visible == confirmed && new PreviewPreferences(key).CustomResolution == confirmed);
            CheckListSelection(scaling, 1, confirmed =>
            {
                var expected = confirmed ? PreviewScalingMode.OneToOne : PreviewScalingMode.Adaptive;
                return aspect.Enabled == !confirmed && preview.Settings.ScalingMode == expected &&
                    new PreviewPreferences(key).Display.ScalingMode == expected;
            });
            aspect.Checked = false;
            controls.OfType<CheckBox>().Single(c => c.Text == "静音子会话").Checked = false;
            var mouse = controls.OfType<SettingsSwitch>().Single(c => c.Text.StartsWith("游戏鼠标模式"));
            Require(!mouse.Checked, "旧配置没有游戏鼠标记录时默认关闭");
            mouse.Checked = true;

            using var reopened = new ParchmentPreviewForm(vault, directory, pollSessions: false, sessionInspector: sessions, settingsKey: key);
            using var classic = new ClassicPreviewForm(key);
            Require(Descendants(reopened).OfType<SettingsSwitch>().Single(c => c.Text.StartsWith("游戏鼠标模式")).Checked &&
                reopened.MouseRelay == null, "重开后记住游戏鼠标，登录前保持普通输入");
            foreach (Form window in new Form[] { reopened, classic })
            {
                // 选择还能往前或往后切换的方向，防止选项恰好位于列表边界而漏报。
                string windowName = window is ClassicPreviewForm ? "经典窗口" : "主窗口";
                foreach (var selector in Descendants(window).OfType<ComboBox>())
                {
                    int saved = selector.SelectedIndex;
                    int delta = SystemInformation.MouseWheelScrollDelta * (saved > 0 ? 1 : -1);
                    SendMessage(selector.Handle, 0x020A, delta << 16, Pack(selector.PointToScreen(new Point(10, 10))));
                    Require(selector.SelectedIndex == saved, $"{windowName}下拉框收起时滚动保留选项「{selector.Items[saved]}」");
                }
                var panel = Descendants(window).OfType<ChildSessionPreviewPanel>().Single();
                Require(panel.PreviewControl.AudioMode == ChildSessionAudioMode.RedirectToThisComputer, "重开后仍向本机播放声音");
                Require(panel.Settings.ScalingMode == PreviewScalingMode.OneToOne && !panel.Settings.PreserveAspectRatio, "重开后保留缩放和比例选择");
                Require(panel.Settings.Resolution == new RemoteDesktopResolution(1920, 1080), "恢复自定义的远端分辨率");
            }
            var restored = Descendants(reopened).OfType<ComboBox>().Single(c => c.AccessibleName == "远端分辨率");
            Require(restored.SelectedIndex == restored.Items.Count - 1, "尺寸与预设相同时仍恢复自定义输入");
            width.Focus();
            width.Text = "1728";
            resolution.Focus();
            resolution.SelectedIndex = 0;
            Require(!width.Visible && preview.Settings.Resolution.Width == 800, "临时选择预设");
            using var upgraded = new ParchmentPreviewForm(vault, directory, pollSessions: false, sessionInspector: sessions,
                settingsKey: key, updateFeed: new ReleaseUpdateFeed(client, "1.1.0", null));
            using var upgradedClassic = new ClassicPreviewForm(key);
            foreach (Form window in new Form[] { upgraded, upgradedClassic })
            {
                var selector = Descendants(window).OfType<SettingsComboBox>().Single(c => c.Items.Count > 2);
                var panel = Descendants(window).OfType<ChildSessionPreviewPanel>().Single();
                Require(panel.Settings.Resolution.Width == 800, "升级后仍使用离开前的预设");
                selector.SelectedIndex = selector.Items.Count - 1;
                Require(panel.Settings.Resolution == new RemoteDesktopResolution(1728, 1080),
                    $"{window.GetType().Name} 重新选择自定义后恢复上次输入");
            }
            original.Close();
            Console.WriteLine("画面和声音设置跨窗口恢复通过。");
            return 0;
        }
        finally { Registry.CurrentUser.DeleteSubKey(key, false); }
    }

    /// <summary>在真实列表中悬停并跨过一次页面轮询，检查字段、联动控件和持久化设置只在点击后变化。</summary>
    private static void CheckListSelection(PaperComboBox selector, int target, Func<bool, bool> matchesSettings)
    {
        object? initial = selector.ConfirmedItem;
        string name = selector.AccessibleName!;
        int changes = 0;
        selector.ConfirmedItemChanged += (_, _) => changes++;
        selector.Focus();
        selector.DroppedDown = true;
        nint list = GetCapture();
        Require(selector.DroppedDown && list != 0 && list != selector.Handle, $"「{name}」的原生列表已捕获鼠标");

        // 长列表在小屏幕上只显示几行，按滚动后实际的首行计算目标的客户区坐标。
        SendMessage(list, 0x0197, target, 0); // LB_SETTOPINDEX
        int first = (int)SendMessage(list, 0x018E, 0, 0); // LB_GETTOPINDEX
        int y = (target - first) * selector.ItemHeight + selector.ItemHeight / 2;
        nint point = Pack(new Point(20, y));
        byte[] before = RenderField(selector);
        SendMessage(list, 0x0200, 0, point);
        Wait(600);
        Require(selector.DroppedDown && selector.SelectedIndex == target && selector.ConfirmedItem == initial &&
            changes == 0 && matchesSettings(false), $"「{name}」悬停只高亮，刷新后仍保留原设置");
        Require(before.SequenceEqual(RenderField(selector)), $"「{name}」悬停期间字段显示不变");
        SendMessage(list, 0x0201, 1, point);
        SendMessage(list, 0x0202, 0, point);
        Require(!selector.DroppedDown && selector.ConfirmedItem == selector.Items[target] &&
            changes == 1 && matchesSettings(true), $"「{name}」点击后应用并保存一次");
    }

    /// <summary>单独绘制当前值所在的设置行，排除弹出列表自身的高亮变化。</summary>
    private static byte[] RenderField(PaperComboBox selector)
    {
        using Bitmap image = new(selector.Width, selector.Height);
        selector.DrawToBitmap(image, selector.ClientRectangle);
        using MemoryStream pixels = new();
        image.Save(pixels, System.Drawing.Imaging.ImageFormat.Bmp);
        return pixels.ToArray();
    }

    /// <summary>读取当前验收线程捕获鼠标的原生列表句柄，所有鼠标消息都定向发送给此列表。</summary>
    [DllImport("user32.dll")]
    private static extern nint GetCapture();

    /// <summary>
    /// 用隔离的注册表键和凭据项检查管理员开关、首次配置提示和两种连接方式。
    /// 用记录侧栏可见性的回调代替 RDP 调用，以便在请求发出的当下验收界面，无需实际登录。
    /// </summary>
    internal static int CheckPrivilegeAndConnect(string? screenshot = null, bool infoOnly = false)
    {
        string id = Guid.NewGuid().ToString("N");
        string key = $@"Software\Sidetto.FrameCheck\{id}";
        var vault = new WindowsChildSessionCredentialStore($"Sidetto.FrameCheck.{id}");
        var sessions = new Program.FirstUseSessions();
        sessions.EnableAsync().GetAwaiter().GetResult();
        var drawerStatesAtRequest = new List<bool>();
        var directRequests = new List<bool>();
        var answers = new Queue<(CredentialChoice, bool)>([(CredentialChoice.Cancel, true),
            (CredentialChoice.Configure, false), (CredentialChoice.Direct, true)]);
        DrawerCollapseTab? tab = null;
        Point originalCursor = Cursor.Position;
        try
        {
            RecoveryPreferences.Write(key, true);
            using var client = new System.Net.Http.HttpClient();
            using Form owner = new() { TopMost = true, ShowInTaskbar = false, Size = new Size(1, 1) };
            bool outside = false;
            using var window = new ParchmentPreviewForm(vault, Path.Combine(Path.GetTempPath(), "Sidetto.FrameCheck", id),
                pollSessions: false, sessionInspector: sessions, settingsKey: key,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null),
                requestPreviewConnection: credentials =>
                {
                    drawerStatesAtRequest.Add(tab!.Visible);
                    directRequests.Add(credentials is null);
                }, askLoginMethod: answers.Dequeue, credentialCheck: new(_ => Task.CompletedTask))
                { TopMost = true, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1000, 760),
                    SettingsWorkArea = bounds => outside ? Screen.GetWorkingArea(bounds) : Program.RightEdge(bounds) };
            owner.Show();
            window.Show(owner);
            window.Activate();
            Program.SetForegroundWindow(window.Handle);
            Wait(180);
            var controls = Descendants(window).ToArray();
            tab = controls.OfType<DrawerCollapseTab>().Single();
            var advanced = controls.OfType<Button>().Single(b => b.Text == "高级设置");
            var connect = controls.OfType<Button>().Single(b => b.Text == "连接");
            var request = controls.OfType<SettingsSwitch>().Single(s => s.Text == "启动时请求管理员权限");
            var remoteEntry = controls.OfType<SettingsActionRow>().Single(b => b.Text == "远程连接与主桌面");
            var startup = controls.OfType<SettingsActionRow>().Single(b => b.Text == "子会话启动项");
            var startupWarning = controls.OfType<PaperInfoButton>().Single(b => b.AccessibleName == "启动项权限提示");
            const string hint = "未获取管理员权限，无法启用";
            advanced.PerformClick();
            var mouse = controls.OfType<SettingsSwitch>().Single(s => s.Text == "游戏鼠标模式（实验版）");
            var mouseInfo = mouse.Controls.OfType<PaperInfoButton>().Single();
            if (screenshot != null) Capture(window, screenshot);
            using var rowGraphics = mouse.CreateGraphics();
            int captionWidth = TextRenderer.MeasureText(rowGraphics, mouse.Text, mouse.Font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            int availableWidth = mouseInfo.Left - PaperFieldSurface.Content(mouse).Left;
            Require(availableWidth >= captionWidth,
                $"游戏鼠标模式标题完整显示（文本需 {captionWidth}px，图标前有 {availableWidth}px，行宽 {mouse.Width}px）");
            CheckMouseInfoSurface(mouse, mouseInfo, screenshot, infoOnly ? window : null);
            var work = Screen.GetWorkingArea(window.Bounds);
            int originalLeft = window.Left;
            if (work.Width >= window.Width + window.LogicalToDeviceUnits(400))
            {
                outside = true;
                window.Left = work.Left + 8;
                Wait(120);
                Require(mouse.FindForm() is SettingsWing, "游戏鼠标行移至外侧栏");
                CheckMouseInfoSurface(mouse, mouseInfo, Path.ChangeExtension(screenshot, "wing.png"), infoOnly ? window : null);
                outside = false;
                window.Left = originalLeft;
                Wait(120);
            }
            if (infoOnly) return 0;
            bool mouseWasChecked = mouse.Checked;
            mouseInfo.PerformClick();
            Require(mouseInfo.Visible && !mouseInfo.BubbleBounds.IsEmpty && mouse.Checked == mouseWasChecked &&
                mouseInfo.AccessibleDescription?.Contains("关闭帧生成") == true &&
                mouseInfo.Right <= PaperFieldSurface.Content(mouse).Right - mouse.LogicalToDeviceUnits(44),
                "鼠标模式说明可独立打开，图标与滑块分开，气泡提示关闭帧生成");
            var mousePopup = mouseInfo.BubbleBounds;
            FindPopupAt(new Point(mousePopup.Left + mousePopup.Width / 2, mousePopup.Top + mousePopup.Height / 2))?.Close();
            Require(controls.OfType<Label>().Any(l => l.Visible && l.Text == "建议开启，否则某些功能无法使用。"), "启动权限说明完整显示");
            foreach (bool? privilege in new bool?[] { false, null })
            {
                window.DisplayPrivilegeCheck(privilege);
                Require(!startup.Enabled && startupWarning.Visible && startupWarning.Enabled && startup.AccessibleDescription == hint,
                    "未确认管理员权限时禁用整个启动项入口");
            }
            remoteEntry.PerformClick();
            var remote = Descendants(window).ToArray();
            var recovery = remote.OfType<SettingsSwitch>().Single(s => s.Text == "远程断开后接回主桌面");
            var warning = remote.OfType<PaperInfoButton>().Single(b => b.AccessibleName == "主桌面恢复权限提示");
            foreach (bool? privilege in new bool?[] { false, null })
            {
                window.DisplayPrivilegeCheck(privilege);
                Require(!recovery.Enabled && !recovery.Checked && warning.Visible && warning.Text == "\uE7BA" &&
                    recovery.AccessibleDescription == hint && request.Enabled && connect.Enabled &&
                    RecoveryPreferences.Read(key), "无管理员权限时恢复开关关闭，原有偏好仍保存");
            }
            var viewport = remote.OfType<Panel>().Single(p => p.AutoScroll && p.Contains(warning));
            viewport.ScrollControlIntoView(warning);
            Wait(100);
            Point anchor = warning.PointToScreen(new Point(warning.Width / 2, warning.Height / 2));
            Cursor.Position = anchor;
            nint hit = WindowFromPoint(anchor);
            Program.GetWindowThreadProcessId(hit, out int occupant);
            Require(hit == warning.Handle, $"三角标记可命中（实际 {Control.FromChildHandle(hit)?.GetType().Name}，窗口进程 {occupant}，验收进程 {Environment.ProcessId}，标记 {warning.Bounds}，视口 {viewport.RectangleToScreen(viewport.ClientRectangle)}）");
            long deadline = Environment.TickCount64 + SystemInformation.MouseHoverTime + 1800;
            while (warning.BubbleBounds.IsEmpty && Environment.TickCount64 < deadline) Wait(30);
            Rectangle popup = warning.BubbleBounds;
            var bubble = popup.IsEmpty ? null : FindPopupAt(new Point(popup.Left + popup.Width / 2, popup.Top + popup.Height / 2));
            Require(bubble is PaperHintBubble && Descendants(bubble).OfType<Label>().Single().Text == hint,
                $"悬停三角标记显示权限说明（目标 {anchor}，命中 {Control.FromChildHandle(WindowFromPoint(anchor))?.AccessibleName}，指针 {Cursor.Position}，弹层 {popup}）");
            bubble!.Close();
            window.DisplayPrivilegeCheck(true);
            Require(recovery.Enabled && recovery.Checked && !warning.Visible, "取得管理员权限后恢复先前开启的偏好");
            recovery.Checked = false;
            window.DisplayPrivilegeCheck(false);
            window.DisplayPrivilegeCheck(true);
            Require(recovery.Enabled && !recovery.Checked && !RecoveryPreferences.Read(key), "先前手动关闭的功能仍然关闭");
            controls.OfType<Button>().Single(b => b.AccessibleName == "返回高级设置").PerformClick();
            Require(startup.Enabled && startup.Visible && !startupWarning.Visible, "管理员窗口可进入启动项设置");

            // 首页连接和高级设置应复用同一张管理页。再次导航到已打开的页面应保留草稿。
            connect.PerformClick();
            var editor = Descendants(window).OfType<InlineCredentialEditor>().Single();
            var submit = Descendants(editor).OfType<Button>().Single(b => b.Text == "保存凭据");
            Require(!Descendants(editor).Any(c => c.Text is "连接" or "保存到本机"), "首次连接直接打开标准凭据设置页");
            submit.PerformClick();
            Require(tab.Visible && editor.Visible && !vault.HasSavedCredentials() && answers.Count == 3,
                "留空保存只在页内提示填写密码");
            Descendants(editor).OfType<TextBox>().Single(t => t.AccessibleName == "密码").Text = "FrameCheck-only";
            connect.PerformClick();
            connect.PerformClick();
            Require(answers.Count == 1 && ReferenceEquals(editor, Descendants(window).OfType<InlineCredentialEditor>().Single())
                && Descendants(editor).OfType<TextBox>().Single(t => t.AccessibleName == "密码").Text == "FrameCheck-only",
                "再次点首页连接先提醒，取消或选择配置保留原页草稿");
            submit.PerformClick();
            Require(drawerStatesAtRequest.Count == 0 && tab.Visible && editor.IsDisposed && vault.HasSavedCredentials(),
                "保存后返回高级设置，等待用户主动连接");
            connect.PerformClick();
            Require(drawerStatesAtRequest.SequenceEqual([false]) && !tab.Visible, "读取保存项后先收起侧栏再请求 RDP");
            vault.Delete();
            connect.PerformClick();
            connect.PerformClick();
            Require(directRequests.SequenceEqual([false, true, true]) && !tab.Visible && !vault.HasSavedCredentials()
                && answers.Count == 0, "跳过提示的选择只在确认直接连接后生效，无密码也能请求 RDP");
            return 0;
        }
        finally
        {
            if (!infoOnly) Cursor.Position = originalCursor;
            vault.Delete();
            Registry.CurrentUser.DeleteSubKey(key, throwOnMissingSubKey: false);
        }
    }

    /// <summary>通过首页按钮和齿轮分别打开同一个抽屉，并在真实窗口上检查布局与日志文本。</summary>
    internal static int Run(ParchmentPreviewForm window, Program.FirstUseSessions sessions, string? screenshot)
    {
        var paper = Descendants(window).OfType<PaperSurface>().Single();
        var caption = Descendants(window).OfType<Button>().Single(b => b.AccessibleName == "高级设置" && b.Parent == window);
        var log = Descendants(window).OfType<RichTextBox>().Single();
        CheckFirstUse(window, sessions, screenshot is null ? null : Path.ChangeExtension(screenshot, "home.png"));
        Require(caption.Visible || window.OwnedForms.OfType<SettingsGear>().Any(f => f.Visible), "首页有标题栏入口");
        foreach (Button action in Descendants(paper).OfType<Button>())
        {
            string face = SelectedTypeface(action);
            Require(face.Contains("HarmonyOS Sans", StringComparison.OrdinalIgnoreCase), $"{action.Text} 的 GDI 字体为 {face}");
        }
        CheckCredentialPage(window, screenshot);
        CheckClassicPasswordField(window);
        Descendants(paper).OfType<Button>().Single(button => button.Text == "高级设置").PerformClick();
        Require(log.Visible && Descendants(window).OfType<Button>().Single(b => b.Text == "登录凭据").Visible, "侧栏设置");
        var drawer = Descendants(window).OfType<Panel>().Single(panel => panel.Parent?.Contains(paper) == true && panel.Contains(log) && !panel.Contains(paper));
        CheckCollapseHover(window, drawer, screenshot);
        var scaling = Descendants(drawer).OfType<ComboBox>().Single(combo => combo.AccessibleName == "画面缩放");
        var resolution = Descendants(drawer).OfType<ComboBox>().Single(combo => combo.AccessibleName == "远端分辨率");
        CheckLogInfo(window, drawer, screenshot);
        int originalResolution = resolution.SelectedIndex;
        resolution.SelectedIndex = resolution.Items.Count - 1;
        var custom = Descendants(drawer).OfType<TextBox>().Where(field => field.AccessibleName is "宽度" or "高度").ToArray();
        Require(custom.Length == 2 && custom.All(field => field.Visible && field.TextAlign == HorizontalAlignment.Right),
            "自定义宽高在行尾直接编辑");
        var width = custom.Single(field => field.AccessibleName == "宽度");
        var height = custom.Single(field => field.AccessibleName == "高度");
        var settings = Descendants(window).OfType<ChildSessionPreviewPanel>().Single();
        CheckPageScroll(window, Descendants(drawer).OfType<Button>().Single(b => b.Text == "登录凭据"), screenshot, "compact");
        width.Focus();
        width.Text = "1728";
        height.Focus();
        Require(settings.Settings.Resolution.Width == 1728, "离开宽度输入框后应用尺寸");
        height.Text = "972";
        SendMessage(height.Handle, 0x0100, (int)Keys.Enter, 0);
        Require(settings.Settings.Resolution == new RemoteDesktopResolution(1728, 972), "回车提交自定义高度");
        height.Text = "99999";
        width.Focus();
        Require(height.Text == "972" && settings.Settings.Resolution.Height == 972, "超出范围时恢复上次有效值");
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "custom.png"));
        resolution.SelectedIndex = originalResolution;
        Require(custom.All(field => !field.Visible), "切回预设分辨率时完整收起尺寸行");
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "overview.png"));
        CheckHover(scaling);
        CheckHover(Descendants(drawer).OfType<SettingsSwitch>().Single(s => s.Text == "保持宽高比"));
        CheckHover(Descendants(drawer).OfType<Button>().Single(b => b.Text == "登录凭据"));
        int originalIndex = scaling.SelectedIndex;
        nint labelPoint = Pack(new Point(20, scaling.Height / 2));
        SendMessage(scaling.Handle, 0x0201, 1, labelPoint);
        SendMessage(scaling.Handle, 0x0202, 0, labelPoint);
        Require(scaling.DroppedDown, "点击设置名称展开原生选项列表");
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "dropdown.png"));
        SendMessage(scaling.Handle, 0x0100, (int)Keys.Down, 0);
        SendMessage(scaling.Handle, 0x0100, (int)Keys.Enter, 0);
        Require(!scaling.DroppedDown && scaling.SelectedIndex != originalIndex, "方向键选项并回车确认");
        scaling.SelectedIndex = originalIndex;
        var disconnect = Descendants(drawer).OfType<Button>().Single(b => b.Text == "断开连接");
        var logoff = Descendants(drawer).OfType<Button>().Single(b => b.Text == "注销子会话…");
        Require(!disconnect.Visible && !logoff.Visible, "首页设置不显示会话操作");
        window.UpdateSessionCommands(false, true);
        var sessionHeading = Descendants(drawer).OfType<Label>().Single(label => label.Text == "当前会话");
        var pictureHeading = Descendants(drawer).OfType<Label>().Single(label => label.Text == "画面与声音");
        Require(!sessionHeading.Visible && !logoff.Visible, "窗口未连接但子会话仍可注销时隐藏当前会话");
        window.UpdateSessionCommands(false, false);
        Require(paper.Controls[0].Right <= drawer.Left, "侧栏打开时首页状态完整可见");
        string longMessage = string.Concat(Enumerable.Repeat("请核对当前会话状态。", 12));
        window.AppendLog(longMessage, LogLevel.Warning);
        window.AppendLog("测试日志", LogLevel.Error);
        Require(log.WordWrap && log.Text.Contains(longMessage) && ColorAt("INFO") != ColorAt("WARNING") &&
            ColorAt("WARNING") != ColorAt("ERROR") && ColorAt("INFO") != ColorAt("ERROR"), "日志全文及分级颜色");
        int start = log.Text.IndexOf(longMessage, StringComparison.Ordinal);
        Require(log.GetPositionFromCharIndex(start).Y < log.GetPositionFromCharIndex(start + longMessage.Length - 1).Y, "长日志换行");
        log.Select(log.TextLength, 0);
        if (screenshot != null) Capture(window, screenshot);
        CheckLogScroll(log);
        log.Focus();
        Click(log);
        for (int i = 0; i < 5; i++)
        {
            Wait(140);
            ThreadGuiInfo state = new() { Size = (uint)Marshal.SizeOf<ThreadGuiInfo>() };
            if (!GetGUIThreadInfo(GetCurrentThreadId(), ref state))
                throw new InvalidOperationException("无法读取界面验收线程的插入光标状态");
            if (state.Caret == log.Handle && (state.Flags & 1) != 0)
                throw new InvalidOperationException("只读日志仍显示输入光标");
        }
        log.Select(start, longMessage.Length);
        window.AppendLog("选区保留检查");
        Require(log.SelectedText == longMessage && log.ReadOnly, "新增记录时保留可复制的日志选区");
        var preview = Descendants(window).OfType<ChildSessionPreviewPanel>().Single();
        preview.SetPreviewState(RdpPreviewConnectionState.Connecting, false, true, false);
        window.SwitchMainView(RdpPreviewConnectionState.Connecting);
        Require(paper.Visible && !preview.PreviewControl.Enabled, "连接期间继续显示纸面首页");
        preview.SetPreviewState(RdpPreviewConnectionState.Connected, false, true, false);
        window.SwitchMainView(RdpPreviewConnectionState.Connected);
        Require(paper.Visible, "目标尚未核验时继续显示首页");
        preview.SetPreviewState(RdpPreviewConnectionState.Connected, true, true, true);
        window.SwitchMainView(RdpPreviewConnectionState.Connected);
        Control gear = caption.Visible ? caption : window.OwnedForms.OfType<SettingsGear>().Single();
        Require(gear.Visible && !log.Visible && gear.RectangleToScreen(gear.ClientRectangle).Bottom <=
            preview.PointToScreen(Point.Empty).Y, "连接后入口留在标题栏，避开预览");
        var hub = new Point(gear.Width / 2, gear.Height / 2);
        Require(WindowFromPoint(gear.PointToScreen(hub)) == gear.Handle, "黄铜齿轮轴心可点击");
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "gear.png"));
        Rectangle initialPreview = preview.Bounds;
        Click(gear);
        Require(log.Visible && gear.Visible && preview.Bounds == initialPreview, "齿轮唤起侧栏且预览尺寸不变");
        window.UpdateSessionCommands(true, false);
        Require(disconnect.Visible && disconnect.Enabled && logoff.Visible && !logoff.Enabled, "目标未核验时只可断开");
        Require(sessionHeading.Visible && sessionHeading.PointToScreen(Point.Empty).Y < pictureHeading.PointToScreen(Point.Empty).Y,
            "连接时当前会话排在画面与声音之前");
        window.UpdateSessionCommands(true, true);
        Require(disconnect.Enabled && logoff.Enabled, "已核验时提供断开和注销");
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "session.png"));
        var tab = Descendants(window).OfType<Button>().Single(b => b.AccessibleName == "收起侧栏");
        Point tabCenter = tab.PointToScreen(new Point(tab.Width / 2, tab.Height / 2));
        Require(WindowFromPoint(tabCenter) == tab.Handle, "预览上可直接点到露出的收起把手");
        Click(tab);
        Require(!log.Visible && !tab.Visible && gear.Visible && WindowFromPoint(tabCenter) != tab.Handle, "关闭侧栏后恢复齿轮并归还把手区域");
        window.SwitchMainView(RdpPreviewConnectionState.Disconnected);
        CheckClose();
        return 0;

        // 读取对应标签的富文本颜色，检查三个级别实际呈现的样式。
        Color ColorAt(string label)
        {
            int index = log.Text.IndexOf(label, StringComparison.Ordinal);
            Require(index >= 0, label);
            log.Select(index, label.Length);
            return log.SelectionColor;
        }
    }

    /// <summary>在图标上悬停后移动到气泡，确认链接保持可用，然后用键盘打开同一个目录。</summary>
    private static void CheckLogInfo(Form window, Control drawer, string? screenshot)
    {
        var info = Descendants(drawer).OfType<ActivityLogInfoButton>().Single();
        Point origin = Cursor.Position;
        try
        {
            using Bitmap background = CaptureArea(window.Bounds);
            // 从窗口内部的另一个控件移入，确保这是一次新的悬停，而不依赖前一个用例还原指针的位置。
            Cursor.Position = window.PointToScreen(new Point(40, 40));
            Wait(80);
            Cursor.Position = info.PointToScreen(new Point(info.Width / 2, info.Height / 2));
            Point anchor = Cursor.Position;
            // 等到系统真正送达悬停并显示气泡再向下移动，避免受屏幕刷新和 UI 消息队列延迟影响。
            long deadline = Environment.TickCount64 + SystemInformation.MouseHoverTime + 1500;
            while (info.BubbleBounds.IsEmpty && Environment.TickCount64 < deadline) Wait(40);
            Require(!info.BubbleBounds.IsEmpty, $"悬停打开日志气泡（图标 {Control.FromChildHandle(WindowFromPoint(anchor))?.AccessibleName}，指针 {Cursor.Position}，目标 {anchor}）");
            Point bubble = new(info.BubbleBounds.Left + info.BubbleBounds.Width / 2, info.BubbleBounds.Top + info.LogicalToDeviceUnits(15));
            Cursor.Position = bubble;
            Wait(380);
            var hit = FindPopupAt(bubble);
            if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "help.png"));
            Require(hit is ToolStripDropDown, "悬停后可移入日志气泡");
            var popup = (ToolStripDropDown)hit!;
            using Bitmap foreground = CaptureArea(popup.Bounds);
            int tip = popup.Padding.Top, radius = popup.LogicalToDeviceUnits(8);
            int peak = popup.Width - popup.LogicalToDeviceUnits(14);
            Point offset = new(popup.Left - window.Left, popup.Top - window.Top);
            // 与同一位置弹出前的背景逐像素比较，避免把日志文字和纸纹误认为抗锯齿过渡。
            bool HasTransition(Rectangle area)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        int before = background.GetPixel(offset.X + x, offset.Y + y).R;
                        int after = foreground.GetPixel(x, y).R;
                        if (after > popup.BackColor.R + 8 && after < before - 8) return true;
                    }
                return false;
            }
            Require(HasTransition(new Rectangle(peak - tip, 0, 2 * tip, tip)) &&
                HasTransition(new Rectangle(0, tip, radius, radius)), "尖角和圆角均有抗锯齿过渡像素");
            var mouseLink = Descendants(popup).OfType<LinkLabel>().Single();
            Cursor.Position = mouseLink.PointToScreen(new Point(mouseLink.Width / 2, mouseLink.Height / 2));
            Wait(60);
            Require(Control.FromChildHandle(WindowFromPoint(Cursor.Position)) == mouseLink, "鼠标能命中日志目录链接");
            Click(mouseLink);
            Require(!popup.Visible, "点击日志目录链接后关闭气泡");
            info.PerformClick();
            var link = Control.FromHandle(GetFocus()) as LinkLabel;
            Require(link != null, "日志目录链接可键盘聚焦");
            // 从键盘消息进入原生链接，与鼠标一样检查目录回调和关闭后的焦点归属。
            PostMessage(link!.Handle, 0x0100, (int)Keys.Enter, 1);
            PostMessage(link.Handle, 0x0101, (int)Keys.Enter, unchecked((int)0xC0000001));
            Wait(80);
            Require(!popup.Visible && info.Focused,
                $"回车打开目录后焦点回到说明按钮（弹层可见 {popup.Visible}，焦点 {Control.FromHandle(GetFocus())?.AccessibleName}）");
        }
        finally { Cursor.Position = origin; }
    }

    /// <summary>沿真实命中窗口向上查找承载说明的弹出层。</summary>
    private static ToolStripDropDown? FindPopupAt(Point point)
    {
        Control? hit = Control.FromChildHandle(WindowFromPoint(point));
        while (hit != null && hit is not ToolStripDropDown) hit = hit.Parent;
        return hit as ToolStripDropDown;
    }

    /// <summary>获取真实指针命中的窗口及当前键盘焦点，验证气泡的原生输入路径。</summary>
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(Point point);
    /// <summary>读取当前测试线程的焦点句柄。</summary>
    [DllImport("user32.dll")] private static extern nint GetFocus();
    /// <summary>只向验收窗口的消息循环投递按键，保留 WinForms 对菜单和对话键的预处理。</summary>
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    /// <summary>向系统查询当前线程的插入光标和闪烁状态。</summary>
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadGuiInfo state);
    /// <summary>只查询本次验收所在的界面线程，避免桌面上其他窗口影响判断。</summary>
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    /// <summary>系统 GUI 线程状态，保留完整原生布局以查询日志查看器的插入光标。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadGuiInfo
    {
        internal uint Size, Flags;
        internal nint Active, Focus, Capture, Menu, Move, Caret;
        internal Rectangle CaretBounds;
    }

    /// <summary>只用内存中的子会话检查首页和关窗提醒。关闭前更换快照，验证没有沿用上轮结果。</summary>
    internal static int CheckHomeSession(string image)
    {
        using var client = new System.Net.Http.HttpClient();
        var sessions = new Program.FirstUseSessions();
        sessions.EnableAsync().GetAwaiter().GetResult();
        var child = new SessionSnapshot(new(9), SessionConnectionState.Disconnected, true, DateTimeOffset.UtcNow);
        foreach (bool removed in new[] { false, true })
        {
            string id = $"Sidetto.FrameCheck.{Guid.NewGuid():N}";
            string key = $@"Software\Sidetto.FrameCheck\{id}";
            sessions.ReadChild = () => child;
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(id), Path.GetDirectoryName(image),
                sessionInspector: sessions, settingsKey: key, updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null))
            {
                ShowInTaskbar = false, Size = new Size(960, 640)
            };
            window.Disposed += (_, _) => Registry.CurrentUser.DeleteSubKey(key, false);
            window.Show();
            Wait(180);
            var home = Descendants(window).OfType<PaperSurface>().Single();
            var button = Descendants(home).OfType<Button>().Single(b => b.Text == "重新连接");
            Require(button.Visible && button.Enabled, "再次打开窗口时可以重新连接");
            if (removed)
            {
                sessions.ReadChild = () => null;
                window.Close();
                Require(window.IsDisposed, "关窗前子会话已注销，直接关闭");
                continue;
            }

            void CheckButton(SessionSnapshot? snapshot, string expected)
            {
                sessions.ReadChild = () => snapshot;
                long until = Environment.TickCount64 + 3000;
                while (button.Text != expected && Environment.TickCount64 < until) Wait(35);
                Require(button.Text == expected && button.Enabled, $"环境检查显示「{expected}」");
            }

            CheckButton(null, "连接");
            ConnectedResizeCheck.ShowPreview(window);
            CheckButton(child, "重新连接");
            Require(home.Visible && button.Visible, "断开后返回环境检查");
            using var shot = new Bitmap(home.Width, home.Height);
            home.DrawToBitmap(shot, home.ClientRectangle);
            shot.Save(image, System.Drawing.Imaging.ImageFormat.Png);
            foreach (string action in new[] { "取消", "仅关闭窗口" })
            {
                bool prompted = false;
                window.BeginInvoke(() =>
                {
                    var dialog = Application.OpenForms.OfType<PaperDialog>().Single();
                    var controls = Descendants(dialog).ToArray();
                    Require(controls.Any(c => c.Text == "子会话 9 尚未注销") &&
                        controls.OfType<Button>().Count() == 2 && dialog.AcceptButton == dialog.CancelButton &&
                        dialog.CancelButton is Button { Text: "取消" }, "关窗时明确提示保留目标且默认取消");
                    var content = dialog.Controls[0];
                    using var reminder = new Bitmap(content.Width, content.Height);
                    content.DrawToBitmap(reminder, content.ClientRectangle);
                    reminder.Save(Path.ChangeExtension(image, "close.png"), System.Drawing.Imaging.ImageFormat.Png);
                    prompted = true;
                    controls.OfType<Button>().Single(b => b.Text == action).PerformClick();
                });
                window.Close();
                Require(prompted && window.IsDisposed == (action == "仅关闭窗口"), $"首页关窗选择「{action}」");
            }
        }
        return 0;
    }

    /// <summary>验收首次使用首页。截图取自交互前的真实窗口，随后分别点击配置和启用并核对结果。</summary>
    internal static void CheckFirstUse(ParchmentPreviewForm window, Program.FirstUseSessions sessions, string? screenshot)
    {
        var home = Descendants(window).OfType<PaperSurface>().Single();
        Button Action(string text) => Descendants(home).OfType<Button>().Single(b => b.Text == text);
        var enable = Action("启用子会话");
        var configure = Action("配置登录凭据");
        var connect = Action("连接");
        var os = Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "操作系统状态");
        // 等待独立的后台系统查询，不以测试机是否为家庭版或专业版决定连接按钮状态。
        long deadline = Environment.TickCount64 + 6000;
        while (os.Text == "正在读取…" && Environment.TickCount64 < deadline) Wait(35);
        Require(os.Visible && os.Text.Contains("Windows", StringComparison.OrdinalIgnoreCase) &&
            !os.Text.Contains("未识别", StringComparison.Ordinal), $"首页读取本机操作系统：{os.Text}");
        Require(enable.Visible && enable.Enabled && configure.Visible && configure.Enabled && !connect.Enabled,
            "首次使用同时显示两个可点击的配置入口");
        if (screenshot is not null) Capture(window, screenshot);

        CheckCommandHover(Action("高级设置"), home);
        CheckCommandHover(configure, home);
        configure.PerformClick();
        Require(Descendants(window).OfType<Button>().Any(b => b.Visible && b.Text == "保存凭据"),
            "子会话未启用时也能从首页进入凭据编辑");
        Descendants(window).OfType<Button>().Single(b => b.Visible && b.AccessibleName == "收起侧栏").PerformClick();
        enable.PerformClick();
        Require(!enable.Visible && connect.Enabled && configure.Visible &&
            Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "子会话功能状态").Text == "已启用",
            "系统确认启用后开放连接，可继续配置凭据");
        CheckEditionHint(window, connect, screenshot);
        CheckRunPrivilege(window, home, connect, screenshot);
        var connection = Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "RDP 连接状态");
        var child = Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "当前子会话状态");
        var existing = new SessionSnapshot(new SessionId(9), SessionConnectionState.Active, true, DateTimeOffset.UtcNow) { IsLocked = false };
        Require(child.Text == "无子会话", "启用子会话功能后，系统仍可没有子会话");

        // 让真实刷新定时器采到下一份快照，同时确认窗口标题和 RDP 状态均来自未连接的客户端。
        void CheckPoll(Func<SessionSnapshot?> readChild, string expected)
        {
            sessions.ReadChild = readChild;
            long until = Environment.TickCount64 + 3000;
            while (child.Text != expected && Environment.TickCount64 < until) Wait(35);
            Require(child.Text == expected && connection.Text == "本窗口未连接" && window.Text.EndsWith("本窗口未连接"),
                $"本窗口未连接时，子会话独立显示「{expected}」（实际为「{child.Text}」）");
        }
        CheckPoll(() => existing, "会话 9 · 活动中");
        if (screenshot is not null) Capture(window, Path.ChangeExtension(screenshot, "active-child.png"));
        CheckPoll(() => existing with { IsLocked = true }, "会话 9 · 已锁定");
        CheckPoll(() => existing with { ConnectionState = SessionConnectionState.Disconnected }, "会话 9 · 已断开");
        CheckPoll(() => existing with { IsLocked = null, StateQueryError = 5 }, "会话 9 · 状态待确认（5）");
        CheckPoll(() => throw new UnauthorizedAccessException("模拟会话查询被拒绝"), "无法确认");
        CheckPoll(() => null, "无子会话");

        window.UpdateHeaderStatus(RdpPreviewConnectionState.Connecting, null);
        Require(connection.Text == "正在连接", "尚在握手的连接不显示已连接");
        window.UpdateHeaderStatus(RdpPreviewConnectionState.Connected, existing.Id);
        Require(connection.Text == "已连接 · 会话 9", "已核验连接显示实际会话编号");
        window.UpdateHeaderStatus(RdpPreviewConnectionState.Disconnected, null);
    }

    /// <summary>先核对启动时采集的权限，再模拟另外两种显示结果，验证提示、警告日志和普通连接入口。</summary>
    private static void CheckRunPrivilege(ParchmentPreviewForm window, Control home, Button connect, string? screenshot)
    {
        Label status = Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "运行权限状态");
        var log = Descendants(window).OfType<RichTextBox>().Single();
        bool elevated = StartupElevation.IsAdministrator();
        const string warning = "普通权限";
        Require(status.Text == (elevated ? "管理员" : warning), "首页显示启动进程的实际权限");
        window.DisplayPrivilegeCheck(false);
        Require(status.Text == warning && status.AccessibleDescription?.Contains("以管理员身份运行") == true
            && log.Text.Contains("子会话启动项控制、主桌面恢复、UU 和 ToDesk 远控恢复") && connect.Enabled, "普通权限说明受限的功能，仍可连接");
        if (screenshot is not null) Capture(window, Path.ChangeExtension(screenshot, "standard-user.png"));
        window.DisplayPrivilegeCheck(null);
        Require(status.Text == "权限未知" && connect.Enabled, "权限读取失败单独提示");
        window.DisplayPrivilegeCheck(true);
        Require(status.Text == "管理员" && connect.Enabled, "管理员权限显示已取得");
        window.DisplayPrivilegeCheck(elevated);
    }

    /// <summary>按 SKU 验证版本分类，用真实指针打开家庭版气泡，退出后还原本机系统信息和鼠标位置。</summary>
    private static void CheckEditionHint(ParchmentPreviewForm window, Button connect, string? screenshot)
    {
        Version win = new(10, 0, 26200);
        var indicator = Descendants(window).OfType<EditionIndicator>().Single();
        var real = WindowsEdition.Read();
        Require(new uint[] { 48, 161, 121, 4 }.All(sku => WindowsEdition.Classify(win, 1, sku, false) == EditionMark.ListedHost)
            && new uint[] { 98, 99, 100, 101 }.All(sku => WindowsEdition.Classify(win, 1, sku, false) == EditionMark.Home)
            && WindowsEdition.Classify(win, 3, 7, false) == EditionMark.Unknown
            && WindowsEdition.Classify(win, 3, 7, true) == EditionMark.ListedHost
            && WindowsEdition.Classify(win, 1, 0xFFFF, false) == EditionMark.Unknown, "版本分类区分专业、工作站、教育、企业、家庭及未知版本");
        var origin = Cursor.Position;
        try
        {
            window.DisplayWindowsEdition(new("Windows 11 专业工作站版", EditionMark.ListedHost));
            Require(indicator.Text == "✓" && !indicator.TabStop, "工作站专业版显示勾");
            window.DisplayWindowsEdition(new("Windows 11 家庭版", WindowsEdition.Classify(win, 1, 101, false)));
            Require(indicator.TabStop && indicator.Text == "\uE7BA" && connect.Enabled, "家庭版显示警告但允许连接");
            Cursor.Position = indicator.PointToScreen(new Point(indicator.Width / 2, indicator.Height / 2));
            Wait(SystemInformation.MouseHoverTime + 220);
            var hit = Control.FromChildHandle(WindowFromPoint(indicator.PointToScreen(new Point(25, indicator.Height + 23))));
            while (hit is not null and not PaperHintBubble) hit = hit.Parent;
            Require(hit is PaperHintBubble && Descendants(hit).OfType<Label>().Any(l => l.Text.Contains("本机子会话")),
                "悬停家庭版图标显示兼容性说明");
            if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "home-edition.png"));
            Cursor.Position = window.PointToScreen(new Point(25, window.Height - 34));
            Wait(550);
            Require(!hit!.Visible, "移出后收起家庭版气泡");
        }
        finally { Cursor.Position = origin; window.DisplayWindowsEdition(real); }
    }

    /// <summary>模拟 Windows 延迟返回，检查重复提交、输错密码、纠正后覆盖以及离开页面时的处理。</summary>
    internal static int CheckCredentialSave(string screenshot)
    {
        var vault = new WindowsChildSessionCredentialStore($"Sidetto.FrameCheck.{Guid.NewGuid():N}");
        var pending = new TaskCompletionSource();
        int attempts = 0;
        var check = new CredentialSaveCheck(_ => { attempts++; return pending.Task; });
        using var body = TheatreTypography.Create(11);
        using var small = TheatreTypography.Create(9);
        using var editor = new InlineCredentialEditor(body, small, true, check, vault.Save, vault.Delete)
        {
            BackColor = Color.FromArgb(244, 238, 224), Size = new Size(345, 380),
        };
        try
        {
            // 只创建编辑器自己的控件句柄，发送消息和截图均无需操作前台窗口。
            editor.CreateControl();
            var children = Descendants(editor).ToArray();
            var user = children.OfType<TextBox>().Single(c => c.AccessibleName == "账户名");
            var password = children.OfType<TextBox>().Single(c => c.AccessibleName == "密码");
            var submit = children.OfType<Button>().Single(c => c.Text == "保存凭据");
            var remove = children.OfType<Button>().Single(c => c.Text == "删除已保存的凭据");
            var hint = children.OfType<SettingsCaption>().Single(c => c.Text.Contains("PIN"));
            var warning = children.OfType<SettingsCaption>().Single(c => c.Text.Contains("连续输错"));
            var helpLink = children.OfType<LinkLabel>().Single(c => c.Text.Contains("忘了密码"));
            Require(hint.Text.Contains("Windows 账户密码") && hint.Text.Contains("不要填写 PIN")
                && editor.IsRowVisible(helpLink) && editor.IsRowVisible(warning) && warning.Text.Contains("锁定"),
                "提交前能看到填写要求、密码帮助和账户锁定提醒");
            user.Text = "PreviousFixture";
            CaptureCredentialPage(editor, Path.ChangeExtension(screenshot, "initial.png"));
            CheckPasswordHelp(screenshot);
            password.Text = "FrameCheck-only";
            using (var previous = CredentialInputDialog.ReadFields(user, "", password)) vault.Save(previous);
            user.Text = "CurrentFixture";
            submit.PerformClick();
            Require(attempts == 0, "空密码在表单内拦下");
            password.Text = "045678";
            SendMessage(password.Handle, 0x0100, (int)Keys.Enter, 0);
            Require(check.IsChecking && !submit.Enabled && !remove.Enabled && !user.Enabled && password.TextLength == 0,
                "回车提交后清空密码，暂停修改和删除");
            submit.PerformClick();
            Require(attempts == 1, "重复点击没有产生额外验证");
            pending.SetException(new System.ComponentModel.Win32Exception(1326));
            Wait(80);
            using (var saved = vault.Read())
                Require(saved?.UserName == "PreviousFixture" && submit.Enabled && remove.Enabled && user.Enabled
                    && user.Text == "CurrentFixture" && password.TextLength == 0 && !password.CanUndo
                    && hint.Text.Contains("PIN") && hint.Text.Contains("密码有误") && hint.Text.Contains("原有凭据已保留")
                    && editor.IsRowVisible(hint) && editor.IsRowVisible(warning),
                    "验证失败保留原凭据和编辑中的账户，PIN 提示可见，密码不能撤销恢复");
            CaptureCredentialPage(editor, screenshot);
            password.Text = "FrameCheck-locked";
            Require(editor.IsRowVisible(warning) && hint.Text == CredentialPasswordHelp.PasswordHint,
                "重新输入时保留账户锁定提醒，清除上次错误");
            editor.Height = 158;
            pending = new();
            submit.PerformClick();
            pending.SetException(new System.ComponentModel.Win32Exception(1909));
            Wait(80);
            Require(hint.Text.Contains("锁定") && !hint.Text.Contains("PIN") && editor.IsRowVisible(hint),
                "小窗口能看到锁定原因");
            password.Text = "123456";
            pending = new();
            submit.PerformClick();
            pending.SetResult();
            Wait(80);
            using (var saved = vault.Read())
                Require(attempts == 3 && saved?.UserName == "CurrentFixture", "纯数字密码通过模拟验证后可以保存");
            user.Text = "DiscardedFixture";
            password.Text = "FrameCheck-discard";
            pending = new();
            submit.PerformClick();
            editor.Dispose();
            pending.SetResult();
            Wait(80);
            using (var saved = vault.Read())
                Require(!check.IsChecking && attempts == 4 && saved?.UserName == "CurrentFixture", "离开编辑页后迟到的成功结果不覆盖凭据");
            return 0;
        }
        finally { vault.Delete(); }
    }

    /// <summary>核对用户需要的登录方式和三个账户类型，只检查重置入口，不打开浏览器。</summary>
    private static void CheckPasswordHelp(string screenshot)
    {
        using var help = new CredentialPasswordHelp();
        var content = help.Controls[0];
        // 在独立控件里完成布局和截图，不激活桌面窗口。
        using var host = new Panel { Size = content.PreferredSize, BackColor = help.BackColor,
            ForeColor = help.ForeColor, Font = help.Font };
        host.Controls.Add(content);
        host.CreateControl();
        host.Size = content.PreferredSize;
        var controls = Descendants(content).ToArray();
        string text = string.Join("\n", controls.Select(c => c.Text));
        Require(new[] { "Win + L", "登录选项", "本地账户", "安全问题", "Microsoft 账户", "工作或学校账户", "远程操作" }.All(text.Contains)
            && controls.OfType<LinkLabel>().Single().Text.Contains("微软官网"), "密码帮助涵盖登录方式和各类账户的重置路径");
        CaptureCredentialPage(content, Path.ChangeExtension(screenshot, "help.png"));
    }

    /// <summary>保存测试控件的实际布局，仅使用虚构账户且密码框为空。</summary>
    private static void CaptureCredentialPage(Control page, string path)
    {
        using var shot = new Bitmap(page.Width, page.Height);
        page.DrawToBitmap(shot, page.ClientRectangle);
        shot.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>从首页与侧栏进入凭据设置，验证密码编辑以及隔离测试条目的保存和删除。</summary>
    private static void CheckCredentialPage(ParchmentPreviewForm window, string? screenshot)
    {
        Button ButtonNamed(string text) => Descendants(window).OfType<Button>().Single(b => b.Visible && (b.Text == text || b.AccessibleName == text));
        TextBox Field(string name) => Descendants(window).OfType<TextBox>().Single(b => b.AccessibleName == name);
        var home = Descendants(window).OfType<PaperSurface>().Single();
        var status = Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "登录凭据状态");
        var rdp = Descendants(home).OfType<Label>().Single(l => l.AccessibleName == "本机远程桌面状态");
        var configure = Descendants(home).OfType<Button>().Single(b => b.Text == "配置登录凭据");
        Require(rdp.Text == "服务和控件就绪" && status.Text == "未保存 · 建议配置", "首页显示本机远程桌面和首次填写状态");
        Descendants(home).OfType<Button>().Single(b => b.Text == "连接").PerformClick();
        Require(Field("账户名").Visible && Field("密码").PasswordChar == '\u00B7', "首次连接使用小圆点遮盖密码");
        Require(Field("账户名").Text == Environment.UserName && Field("密码").TextLength == 0 &&
            !Field("账户名").Focused && !Field("密码").Focused, "首次连接预填当前账户名，等待用户选择输入框");
        Require(ButtonNamed("保存凭据").Visible, "从首页连接进入标准登录凭据页");
        Field("密码").Text = "frame-check-discard";
        var password = Field("密码");
        password.Focus();
        password.Select(2, 4);
        var eye = ButtonNamed("显示密码");
        Require(password.Right < eye.Left && password.Parent == eye.Parent, "眼睛位于密码输入框右侧");
        Click(eye);
        Require(password.PasswordChar == '\0' && eye.AccessibleName == "隐藏密码" && password.Text == "frame-check-discard" &&
            password.SelectionStart == 2 && password.SelectionLength == 4, "显示密码保留原文和选区");
        eye.PerformClick();
        Require(password.PasswordChar == '\u00B7' && eye.AccessibleName == "显示密码" && password.Text == "frame-check-discard",
            "再次点击恢复小圆点遮盖");
        password.Select(password.TextLength, 0);
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "password-masked.png"));
        eye.PerformClick();
        Click(Descendants(window).OfType<Label>().Single(label => label.Visible && !home.Contains(label) && label.Text == "登录凭据"));
        Require(!password.Focused && password.TextLength > 0, "点击侧栏标题退出编辑并保留草稿");
        password.Focus();
        Click(home);
        Require(!password.Focused, "点击首页纸面退出编辑");
        Click(password);
        Require(password.Focused, "再次点击输入区即可继续编辑");
        Descendants(window).OfType<Button>().Single(b => b.AccessibleName == "返回高级设置").PerformClick();
        ButtonNamed("登录凭据").PerformClick();
        Require(Field("密码").TextLength == 0 && Field("密码").PasswordChar == '\u00B7' && !Field("所属域").Visible,
            "重新进入时清空草稿、遮盖密码并收起域");
        CheckHover(Field("密码").Parent!);
        Field("密码").Text = "frame-check-close";
        ButtonNamed("收起侧栏").PerformClick();
        Descendants(home).OfType<Button>().Single(b => b.Text == "高级设置").PerformClick();
        ButtonNamed("登录凭据").PerformClick();
        Require(Field("密码").TextLength == 0, "收起侧栏后重新进入凭据页，密码草稿已清除");
        if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "credentials.png"));
        Field("账户名").Text = "PreviewFixture";
        Field("密码").Text = "FrameCheck-only";
        Descendants(window).OfType<CheckBox>().Single(b => b.Text == "高级选项（域账户）").Checked = true;
        Field("所属域").Text = "TEST";
        ButtonNamed("保存凭据").PerformClick();
        Require(status.Text == "已保存到本机" && !configure.Visible, "保存成功后立即更新首页并收起引导");
        ButtonNamed("登录凭据").PerformClick();
        Field("密码").Text = "FrameCheck-replacement";
        ButtonNamed("保存凭据").PerformClick();
        Require(status.Text == "已保存到本机", "覆盖已有凭据后首页仍显示已保存");
        ButtonNamed("登录凭据").PerformClick();
        Require(Field("账户名").Text == Environment.UserName && Field("密码").TextLength == 0 && Field("所属域").TextLength == 0 &&
            !Field("所属域").Visible && !Field("账户名").Focused && !Field("密码").Focused, "已有保存项时只预填当前账户名，等待用户点击");
        ButtonNamed("删除已保存的凭据").PerformClick();
        ButtonNamed("取消").PerformClick();
        Require(ButtonNamed("删除已保存的凭据").Visible && status.Text == "已保存到本机", "取消删除保留原凭据状态");
        ButtonNamed("删除已保存的凭据").PerformClick();
        Descendants(window).OfType<CheckBox>().Single(b => b.Text == "高级选项（域账户）").Checked = true;
        CheckPageScroll(window, ButtonNamed("确认删除"), screenshot, "compact-credentials");
        ButtonNamed("确认删除").PerformClick();
        Require(status.Text == "未保存 · 建议配置" && configure.Visible, "确认删除后首页立即恢复配置入口");
        Require(Field("账户名").TextLength == 0, "侧栏确认删除测试凭据");
        ButtonNamed("收起侧栏").PerformClick();
    }

    /// <summary>经典窗口共用相同的遮盖和眼睛按钮。使用独立的测试目标名，仅在编辑器内切换显示。</summary>
    private static void CheckClassicPasswordField(Form owner)
    {
        var vault = new WindowsChildSessionCredentialStore($"Sidetto.FrameCheck.{Guid.NewGuid():N}");
        using CredentialInputDialog dialog = new(vault, new(_ => Task.CompletedTask));
        dialog.Show(owner);
        var eye = Descendants(dialog).OfType<PasswordVisibilityButton>().Single();
        var field = eye.Parent!.Controls.OfType<TextBox>().Single();
        Require(field.PasswordChar == '\u00B7' && eye.Left >= field.Right && eye.Width > 0,
            "经典凭据窗口在小圆点密码框右侧显示眼睛");
        field.Text = "classic-fixture";
        eye.PerformClick();
        Require(field.PasswordChar == '\0' && field.Text == "classic-fixture", "经典窗口可查看本次输入");
        field.Clear();
        Require(field.PasswordChar == '\u00B7' && eye.AccessibleName == "显示密码", "清空后再次输入仍默认遮盖");
        dialog.Close();
    }

    /// <summary>在最小窗口操作真实页面，核对系统滚动条裁切、滚轮、拖动、键盘导航和固定日志的位置。</summary>
    private static void CheckPageScroll(Form window, Button last, string? screenshot, string captureName)
    {
        Size original = window.Size;
        Control frame = Descendants(window).OfType<PaperTextFrame>().Single();
        try
        {
            window.Size = window.MinimumSize;
            var page = Descendants(window).OfType<PaperScrollPage>().Single(p => p.Visible && p.Contains(last));
            var viewport = Descendants(page).OfType<Panel>().Single(p => p.AutoScroll);
            Control clip = viewport.Parent!;
            viewport.AutoScrollPosition = Point.Empty;
            Wait(60);
            Rectangle fixedLog = frame.RectangleToScreen(frame.ClientRectangle);
            Require(viewport.VerticalScroll.Visible && viewport.ClientSize.Width == clip.Width &&
                clip.Width < page.Width && viewport.Width > clip.Width, "最小窗口裁掉系统滚动条并保留贴边滑块");
            SendMessage(viewport.Handle, 0x020A, -120 << 16, Pack(viewport.PointToScreen(new Point(20, 20))));
            Require(viewport.AutoScrollPosition.Y < 0, "页面内容响应滚轮");
            viewport.AutoScrollPosition = Point.Empty;
            int x = page.Width - page.LogicalToDeviceUnits(5);
            nint top = Pack(new Point(x, page.LogicalToDeviceUnits(6)));
            nint bottom = Pack(new Point(x, page.Height - 1));
            SendMessage(page.Handle, 0x0201, 1, top);
            SendMessage(page.Handle, 0x0200, 1, bottom);
            SendMessage(page.Handle, 0x0202, 0, bottom);
            Rectangle visible = clip.RectangleToScreen(clip.ClientRectangle);
            // 末端可能是版本说明；可聚焦的最后一个按钮在下方的键盘步骤另行验证。
            Require(-viewport.AutoScrollPosition.Y == viewport.DisplayRectangle.Height - viewport.ClientSize.Height,
                "拖动设置滑块可以到达内容末端");
            Require(!page.Capture && frame.RectangleToScreen(frame.ClientRectangle) == fixedLog, "松开滑块后释放捕获且日志位置固定");
            if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, $"{captureName}.png"));
            // 由首页第一项依 Tab 顺序前进，屏外的操作获得焦点时必须被滚入视口。
            Control? focused = null;
            viewport.SelectNextControl(null, true, true, true, false);
            for (int i = 0; i < 40 && !last.Focused; i++)
            {
                focused = Control.FromHandle(GetFocus());
                if (!viewport.SelectNextControl(focused, true, true, true, false)) break;
            }
            Require(last.Focused && visible.Contains(last.RectangleToScreen(last.ClientRectangle)),
                $"键盘可进入末端操作并显示整行（当前焦点 {Control.FromHandle(GetFocus())?.AccessibleName}，末项 {last.RectangleToScreen(last.ClientRectangle)}，视口 {visible}）");
            // 放大时日志框也会增长，因此按日志完整高度预留空间，再验证滚动条退出。
            window.Height += viewport.DisplayRectangle.Height - viewport.ClientSize.Height + window.LogicalToDeviceUnits(136);
            Wait(60);
            bool overflow = viewport.Controls[0].Height > viewport.ClientSize.Height;
            Require(viewport.VerticalScroll.Visible == overflow &&
                clip.Width == page.ClientSize.Width - (overflow ? page.LogicalToDeviceUnits(12) : 0),
                $"放大后按实际内容分配滑块位置（内容 {viewport.Controls[0].Height}，视口 {viewport.ClientSize.Height}）");
        }
        finally { window.Size = original; }
    }

    /// <summary>在设置侧栏展开时点击真实标题栏按钮，检查还原后不保留高亮，重新悬停仍有反馈。</summary>
    internal static int CheckCaptionButtons(Form window)
    {
        Button minimize = window.Controls.OfType<Button>().Single(b => b.AccessibleName == "最小化");
        Button maximize = window.Controls.OfType<Button>().Single(b => b.AccessibleName == "最大化");
        Point original = Cursor.Position;
        Point away = window.PointToScreen(new Point(window.ClientSize.Width / 2, window.ClientSize.Height / 2));
        try
        {
            Descendants(window).OfType<Button>().Single(b => b.Text == "高级设置").PerformClick();
            var content = Descendants(window).OfType<Button>().Single(b => b.Text == "登录凭据");
            Require(content.Focus(), "先将键盘焦点放在设置侧栏");
            HoverCaption(minimize);
            Click(minimize);
            Wait(400);
            Require(window.WindowState == FormWindowState.Minimized, "点击最小化进入任务栏");
            Cursor.Position = away;
            // 发送系统还原命令，不点击内容区，否则会意外改变焦点而掩盖残留状态。
            SendMessage(window.Handle, 0x0112, 0xF120, 0); // WM_SYSCOMMAND / SC_RESTORE
            window.Activate();
            Wait(400);
            Require(window.WindowState == FormWindowState.Normal, "从最小化还原到普通窗口");
            bool passed = CheckCaptionFace(minimize, false, "最小化后还原");
            Require(content.Focused, "从任务栏还原后保留设置项焦点");

            foreach (FormWindowState target in new[] { FormWindowState.Maximized, FormWindowState.Normal })
            {
                HoverCaption(maximize);
                Click(maximize);
                Wait(400);
                Require(window.WindowState == target, $"点击标题键切换到 {target}");
                // 通常窗口换位已使按钮离开指针；小屏上两种窗口宽度可能相同，此时显式移开。
                if (maximize.RectangleToScreen(maximize.ClientRectangle).Contains(Cursor.Position))
                {
                    Cursor.Position = away;
                    Wait(100);
                }
                passed &= CheckCaptionFace(maximize, false, target == FormWindowState.Maximized ? "最大化后" : "还原大小后");
                Require(content.Focused, $"切换窗口大小不抢走设置项焦点（焦点 {Control.FromHandle(GetFocus())?.GetType().Name}，活动项 {window.ActiveControl?.Text}）");
            }
            HoverCaption(window.Controls.OfType<Button>().Single(b => b.AccessibleName == "关闭"));
            maximize.AccessibilityObject.DoDefaultAction();
            Require(window.WindowState == FormWindowState.Maximized, "辅助技术仍可调用窗口命令");
            maximize.PerformClick();
            Require(window.WindowState == FormWindowState.Normal, "程序仍可调用还原命令");
            return passed ? 0 : 1;
        }
        finally { Cursor.Position = original; }
    }

    /// <summary>同步发送移入和移出消息，收进托盘前刻意省略最后一次移出，检查还原后按钮的底色。</summary>
    internal static void CheckAssistantCaption(AssistantWindow assistant)
    {
        var minimize = assistant.Controls.OfType<Button>().Single(b => b.AccessibleName == "最小化到系统托盘");
        var content = Descendants(assistant).OfType<SettingsActionRow>().Single(row => row.Visible);
        Require(content.Focus(), "先将焦点放在助手内容区");
        Point title = assistant.PointToScreen(new Point(assistant.ClientSize.Width / 2, minimize.Top + minimize.Height / 2));
        Require(SendMessage(assistant.Handle, 0x0084, 0, Pack(title)) == 2 && minimize.Bottom == assistant.Padding.Top &&
            minimize.Width == assistant.LogicalToDeviceUnits(44) && minimize.Height == assistant.LogicalToDeviceUnits(30),
            "助手标题栏可拖动，最小化按钮和主窗口同尺寸");
        CheckCaptionHover(minimize);
        SendMessage(minimize.Handle, 0x0200, 0, Pack(new Point(minimize.Width / 2, minimize.Height / 2)));
        CheckButtonColor(minimize, true, "再次悬停");
        Click(minimize);
        Require(!assistant.Visible && !assistant.IsDisposed, "点击助手最小化按钮收进托盘");
        assistant.OpenFromTray();
        CheckButtonColor(minimize, false, "托盘还原");
        Require(!minimize.Focused && content.Focused, "助手还原后保留内容区焦点");
        CheckCaptionHover(minimize);
    }

    /// <summary>给测试窗口的按钮发送鼠标消息，保留桌面上实际的指针位置。</summary>
    internal static void CheckCaptionHover(Button button)
    {
        SendMessage(button.Handle, 0x0200, 0, Pack(new Point(button.Width / 2, button.Height / 2)));
        CheckButtonColor(button, true, "鼠标悬停");
        SendMessage(button.Handle, 0x02A3, 0, 0);
        CheckButtonColor(button, false, "鼠标移开");
    }

    /// <summary>从控件实际绘制的按钮上沿取色，避开中间的窗口符号和两侧圆角。</summary>
    private static void CheckButtonColor(Button button, bool hovered, string stage)
    {
        using var image = new Bitmap(button.Width, button.Height);
        button.DrawToBitmap(image, button.ClientRectangle);
        Color actual = image.GetPixel(button.Width / 2, button.LogicalToDeviceUnits(4));
        Color expected = hovered ? button.FlatAppearance.MouseOverBackColor : WindowCaption.Background;
        Require(actual.ToArgb() == expected.ToArgb(), $"{button.AccessibleName} {stage}，实际 {actual.Name}，预期 {expected.Name}");
    }

    /// <summary>移入按钮并确认真实悬停色；防止通过完全禁用高亮使回归用例误通过。</summary>
    private static void HoverCaption(Button button)
    {
        Point target = button.PointToScreen(new Point(button.Width / 2, button.Height / 2));
        Cursor.Position = target;
        Wait(100);
        Require(WindowFromPoint(Cursor.Position) == button.Handle,
            $"鼠标命中{button.AccessibleName}（目标 {target}，指针 {Cursor.Position}）");
        Require(CheckCaptionFace(button, true, $"{button.AccessibleName} 悬停"), "标题键显示真实悬停反馈");
    }

    /// <summary>在按钮上缘内侧避开字形和圆角取样，并确认采样点属于本次验收的窗口。</summary>
    private static bool CheckCaptionFace(Button button, bool hovered, string stage)
    {
        Point sample = button.PointToScreen(new Point(button.Width / 2, button.LogicalToDeviceUnits(4)));
        Require(WindowFromPoint(sample) == button.Handle, "标题键采样点未被遮挡");
        using Bitmap pixel = CaptureArea(new Rectangle(sample, new Size(1, 1)));
        Color actual = pixel.GetPixel(0, 0);
        Color expected = hovered ? button.FlatAppearance.MouseOverBackColor : button.BackColor;
        Console.WriteLine($"{stage}：实际 {actual.Name}，预期 {expected.Name}，按钮有焦点={button.Focused}");
        return actual.ToArgb() == expected.ToArgb();
    }

    /// <summary>在首页浅色按钮上比较鼠标进出前后的实色像素，避开文字、光标和圆角。</summary>
    private static void CheckCommandHover(Button button, Control home)
    {
        Point original = Cursor.Position;
        Point paper = home.PointToScreen(new Point(12, 12));
        Point sample = button.PointToScreen(new Point(button.Width / 2, button.LogicalToDeviceUnits(3)));
        Rectangle pixel = new(sample, new Size(1, 1));
        try
        {
            Cursor.Position = paper;
            Wait(80);
            using Bitmap idle = CaptureArea(pixel);
            Cursor.Position = button.PointToScreen(new Point(button.Width / 2, button.Height / 2));
            Wait(80);
            using Bitmap hovered = CaptureArea(pixel);
            Cursor.Position = paper;
            Wait(80);
            using Bitmap restored = CaptureArea(pixel);
            Color before = idle.GetPixel(0, 0), after = hovered.GetPixel(0, 0);
            Require(before.G - after.G >= 16 && before == restored.GetPixel(0, 0),
                $"{button.Text} 悬停时按钮加深，移出后恢复原色");
        }
        finally { Cursor.Position = original; }
    }

    /// <summary>分别经过分隔线两边的半圆，核对圆面反馈、圆外透底和移出后的提示状态。</summary>
    private static void CheckCollapseHover(Form window, Control drawer, string? screenshot)
    {
        var tab = Descendants(window).OfType<DrawerCollapseTab>().Single();
        Point original = Cursor.Position;
        Rectangle bounds = tab.RectangleToScreen(tab.ClientRectangle);
        int center = drawer.PointToScreen(Point.Empty).X - bounds.Left;
        int sampleY = tab.Height / 4;
        Point outside = new(tab.Width - 2, 1);
        Point away = new(bounds.Left - tab.LogicalToDeviceUnits(15), bounds.Top);
        try
        {
            Cursor.Position = away;
            Wait(80);
            using Bitmap idle = CaptureArea(bounds);
            Color idleFace = idle.GetPixel(center, sampleY);
            Require(idleFace.G - drawer.BackColor.G >= 10 && idleFace.G - tab.FlatAppearance.MouseOverBackColor.G >= 10 &&
                idle.GetPixel(outside.X, outside.Y).ToArgb() == drawer.BackColor.ToArgb(), "常态圆钮与侧栏纸色可区分，圆外显示侧栏原色");
            if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "collapse-idle.png"));
            foreach (int x in new[] { tab.Width / 4, tab.Width * 3 / 4 })
            {
                Cursor.Position = new Point(bounds.Left + x, bounds.Top + bounds.Height / 2);
                Wait(80);
                using Bitmap hovered = CaptureArea(bounds);
                Require(hovered.GetPixel(center - 2, sampleY).ToArgb() == tab.FlatAppearance.MouseOverBackColor.ToArgb() &&
                    hovered.GetPixel(center + 2, sampleY).ToArgb() == tab.FlatAppearance.MouseOverBackColor.ToArgb() &&
                    hovered.GetPixel(outside.X, outside.Y) == idle.GetPixel(outside.X, outside.Y) &&
                    WindowFromPoint(tab.PointToScreen(outside)) != tab.Handle, "两侧半圆同色高亮，圆外保留原色与原命中窗口");
            }
            Wait(SystemInformation.MouseHoverTime + 200);
            var popup = Control.FromChildHandle(WindowFromPoint(new Point(bounds.Left, bounds.Bottom + tab.LogicalToDeviceUnits(16))));
            while (popup != null && popup is not PaperHintBubble) popup = popup.Parent;
            Require(popup is PaperHintBubble { Visible: true }, "停留后把手左下方显示纸面提示");
            if (screenshot != null) Capture(window, Path.ChangeExtension(screenshot, "collapse-hover.png"));
            Cursor.Position = away;
            Wait(80);
            using Bitmap restored = CaptureArea(bounds);
            Require(!popup!.Visible && restored.GetPixel(center, sampleY) == idleFace,
                "移出后提示收起，圆钮恢复浅纸色");
        }
        finally { Cursor.Position = original; }
    }

    /// <summary>移动指针经过开关与说明按钮，再移出整行，用实际窗口像素核对按钮四角和行底色。</summary>
    private static void CheckMouseInfoSurface(SettingsSwitch row, PaperInfoButton info, string? screenshot, Form? movingWindow)
    {
        Rectangle icon = info.Bounds;
        foreach (var (pointer, expected, state) in new[]
        {
            (new Point(24, row.Height / 2), PaperFieldSurface.Hover, "文字悬停"),
            (new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2), PaperFieldSurface.Hover, "图标悬停"),
            (new Point(24, -8), PaperFieldSurface.Paper, "移出整行"),
        })
        {
            if (movingWindow == null) Cursor.Position = row.PointToScreen(pointer);
            else
            {
                // 指针被其他程序固定时，只移动验收窗口，模拟设置信息从指针下方经过。
                Point from = row.PointToScreen(pointer);
                movingWindow.Location += new Size(Cursor.Position.X - from.X, Cursor.Position.Y - from.Y);
            }
            Wait(80);
            // 外侧栏移动或仅开关行重绘时，说明按钮可能收不到鼠标消息。
            row.Invalidate(invalidateChildren: false);
            row.Update();
            Wait(40);
            var bounds = row.RectangleToScreen(row.ClientRectangle);
            bool hit = state == "移出整行" ? !bounds.Contains(Cursor.Position) :
                WindowFromPoint(Cursor.Position) == (state == "图标悬停" ? info.Handle : row.Handle);
            Require(hit, $"{state}时命中预期区域");
            using var image = CaptureArea(bounds);
            if (screenshot != null && state == "文字悬停") image.Save(Path.ChangeExtension(screenshot, "row-hover.png"));
            var samples = new[] { new Point(icon.Left - 2, icon.Top + 2), new Point(icon.Left + 2, icon.Top + 2),
                new Point(icon.Right - 3, icon.Top + 2), new Point(icon.Left + 2, icon.Bottom - 3),
                new Point(icon.Right - 3, icon.Bottom - 3) };
            int ink = 0;
            for (int y = icon.Top + 3; y < icon.Bottom - 3; y++)
            for (int x = icon.Left + 3; x < icon.Right - 3; x++)
                if (image.GetPixel(x, y).R < expected.R - 40) ink++;
            Require(ink >= 12, $"{state}时说明图标可见（{row.FindForm()?.GetType().Name}，图标区域 {icon}，深色像素 {ink}）");
            Require(info.BackColor == expected && samples.All(p => image.GetPixel(p.X, p.Y).ToArgb() == expected.ToArgb()),
                $"{state}时说明按钮与整行同色（目标 {row.PointToScreen(pointer)}，实际 {Cursor.Position}，" +
                $"命中 {Control.FromChildHandle(WindowFromPoint(Cursor.Position))?.GetType().Name}，" +
                $"期望 {expected.ToArgb():X8}，采样 {string.Join('/', samples.Select(p => image.GetPixel(p.X, p.Y).ToArgb().ToString("X8")))}）");
        }
    }

    /// <summary>移动真实指针经过名称、空白和值，读取整行两端的合成像素。退出后复原指针位置。</summary>
    private static void CheckHover(Control row)
    {
        Point original = Cursor.Position;
        Rectangle bounds = row.RectangleToScreen(row.ClientRectangle);
        using Bitmap strip = new(bounds.Width, 1);
        using Graphics graphics = Graphics.FromImage(strip);
        try
        {
            foreach (int x in new[] { 18, bounds.Width / 2, bounds.Width - 20 })
            {
                Cursor.Position = new Point(bounds.Left + x, bounds.Top + bounds.Height / 2);
                Wait(80);
                DwmFlush();
                graphics.CopyFromScreen(bounds.Left, Cursor.Position.Y, 0, 0, strip.Size);
                Require(new[] { 3, bounds.Width - 4 }.All(edge => strip.GetPixel(edge, 0).ToArgb() ==
                    PaperFieldSurface.Hover.ToArgb()), $"{row.AccessibleName ?? row.Text} 悬停 {x}，行首和行尾同色");
                if (row.Top > 0 && row.Parent is SettingsList list && row.Bottom < list.Height)
                {
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, strip.Size);
                    Require(strip.GetPixel(bounds.Width / 2, 0).ToArgb() == PaperFieldSurface.Hover.ToArgb(), "悬停覆盖上分隔线");
                    graphics.CopyFromScreen(bounds.Left, bounds.Bottom, 0, 0, strip.Size);
                    Require(strip.GetPixel(bounds.Width / 2, 0).ToArgb() != Color.FromArgb(226, 216, 197).ToArgb(), "悬停隐藏下分隔线");
                }
            }
        }
        finally { Cursor.Position = original; Wait(40); }
    }

    /// <summary>通过日志右缘的鼠标消息拖动滑块，检查原生日志的首行、滚轮和选区。</summary>
    private static void CheckLogScroll(RichTextBox log)
    {
        Control frame = log.Parent!;
        int x = frame.Width - frame.LogicalToDeviceUnits(5);
        const int firstLine = 0x00CE;
        int selection = log.SelectionStart;
        int last = (int)SendMessage(log.Handle, firstLine, 0, 0);
        Require(last > 0, "长日志已滚到末页");
        Point bottom = new(x, frame.Height - frame.Padding.Bottom - 2), top = new(x, frame.Padding.Top);
        SendMessage(frame.Handle, 0x0201, 1, Pack(bottom));
        SendMessage(frame.Handle, 0x0200, 1, Pack(top));
        SendMessage(frame.Handle, 0x0202, 0, Pack(top));
        Require((int)SendMessage(log.Handle, firstLine, 0, 0) == 0 && log.SelectionStart == selection, "贴边滑块可拖至首行并保留选区");
        SendMessage(log.Handle, 0x020A, -120 << 16, Pack(log.PointToScreen(new Point(20, 20))));
        Require((int)SendMessage(log.Handle, firstLine, 0, 0) > 0, "正文响应滚轮");
    }

    /// <summary>读取原生按钮实际使用的字族名。检查私有字体在 GDI 中也已注册，而非只在 Font 对象上同名。</summary>
    private static string SelectedTypeface(Control control)
    {
        using Graphics graphics = control.CreateGraphics();
        nint dc = graphics.GetHdc();
        // 自绘 Flat 按钮用 TextRenderer 绘字，未必持有 WM_GETFONT 句柄；用它实际的 Font 建立等价的 GDI 字体。
        nint handle = SendMessage(control.Handle, 0x0031, 0, 0);
        bool ownsFont = handle == 0;
        if (ownsFont) handle = control.Font.ToHfont();
        nint original = SelectObject(dc, handle);
        try
        {
            StringBuilder name = new(64);
            GetTextFace(dc, name.Capacity, name);
            return name.ToString();
        }
        finally
        {
            SelectObject(dc, original);
            if (ownsFont) DeleteObject(handle);
            graphics.ReleaseHdc(dc);
        }
    }

    /// <summary>截取真实桌面合成帧，保留内框、字体与控件显示位置供核对。</summary>
    internal static void Capture(Form window, string path)
    {
        window.Refresh();
        using Bitmap image = CaptureArea(window.Bounds);
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>读取指定屏幕区域的最终颜色，包含纸面及桌面合成后的透明边缘。</summary>
    private static Bitmap CaptureArea(Rectangle bounds)
    {
        DwmFlush();
        Bitmap image = new(bounds.Width, bounds.Height);
        using Graphics graphics = Graphics.FromImage(image);
        graphics.CopyFromScreen(bounds.Location, Point.Empty, image.Size);
        return image;
    }

    /// <summary>等候桌面提交刚刚刷新的窗口。</summary>
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    /// <summary>在测试 DC 中临时使用控件正在使用的原生字体。</summary>
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    /// <summary>释放测试为自绘控件临时生成的 GDI 字体。</summary>
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    /// <summary>从 GDI 读取实际选中的字族，而非查询应用请求的名称。</summary>
    [DllImport("gdi32.dll", EntryPoint = "GetTextFaceW", CharSet = CharSet.Unicode)]
    private static extern int GetTextFace(nint dc, int capacity, StringBuilder name);

    /// <summary>用真实工作区检查三种入口、内外换边、贴顶、最小化和凭据草稿，不发起连接。</summary>
    internal static void CheckEntries(ParchmentPreviewForm window, string key, string? screenshot)
    {
        var work = Screen.FromControl(window).WorkingArea;
        int gap = window.LogicalToDeviceUnits(54);
        window.Bounds = new(work.Left + 8, work.Top + gap, window.Width,
            Math.Max(window.Height, Math.Min(work.Height - gap - 12, window.LogicalToDeviceUnits(790))));
        Wait(200);
        var controls = Descendants(window).ToArray();
        var log = controls.OfType<ActivityLogView>().Single();
        var tab = controls.OfType<DrawerCollapseTab>().Single();
        var standard = controls.OfType<Button>().Single(b => b.Parent == window && b.AccessibleName == "高级设置");
        var hotkeys = controls.OfType<SettingsActionRow>().Single(b => b.Text == "全局快捷键设置");
        var decoration = controls.OfType<SettingsActionRow>().Single(b => b.Text == "装饰");
        var back = controls.OfType<Button>().Single(b => b.AccessibleName == "返回高级设置");
        var gear = window.OwnedForms.OfType<SettingsGear>().Single();
        var original = window.Bounds;
        var start = gear.Bounds;
        Require(start.Top < window.Top && start.Bottom <= window.Top + window.Padding.Top, "入口横跨标题栏上沿");
        if (screenshot != null)
        {
            using var image = CaptureArea(Rectangle.Intersect(Rectangle.Inflate(original, 6, gap), work));
            image.Save(screenshot, System.Drawing.Imaging.ImageFormat.Png);
        }
        var hit = WindowFromPoint(gear.PointToScreen(new(gear.Width / 2, gear.Height / 2)));
        Require(hit == gear.Handle, $"齿轮轴心可点击，主窗 {original}，齿轮 {start}，命中 {Control.FromHandle(hit)}");
        Click(gear);
        Wait(380);
        var wing = log.FindForm() as SettingsWing;
        Require(log.Visible && !Descendants(log.FindForm()!).OfType<SettingsStyleOption>().Any(),
            "高级设置总览暂不加载样式列表");
        if (wing != null)
        {
            Require(!tab.Visible && wing.Left > window.Right && wing.Right <= work.Right && gear.Left > window.Right &&
                gear.Top == start.Top && wing.Height == window.Height, "外展停靠、滚动落点和主窗对齐");
            var target = WindowFromPoint(gear.PointToScreen(new(gear.Width / 2, gear.Height * 2 / 3)));
            Require(target == gear.Handle, $"展开后设置窗没有挡住齿轮，命中 {Control.FromHandle(target)?.GetType().Name}");
            if (screenshot != null)
            {
                using var opened = CaptureArea(Rectangle.FromLTRB(window.Left, work.Top, wing.Right, wing.Bottom));
                opened.Save(Path.ChangeExtension(screenshot, "opened.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        else Require(work.Right - window.Right < window.LogicalToDeviceUnits(386) && tab.Visible, "小屏自动内展");
        Click(gear);
        Wait(300);
        Require(gear.Bounds == start && !log.Visible && WindowFromPoint(gear.PointToScreen(new(gear.Width / 2,
            gear.Height / 2))) == gear.Handle, "齿轮滚回原位后仍可点击");
        Click(gear);
        Wait(300);
        Require(log.Visible && log.FindForm() == (wing as Form ?? window), "再次打开时复用原有设置页");
        var area = Rectangle.FromLTRB(window.Left, work.Top, wing?.Right ?? window.Right, window.Bottom);
        var viewport = controls.OfType<Panel>().Single(c => c.AutoScroll && c.Contains(decoration));
        viewport.ScrollControlIntoView(decoration);
        Wait(100);
        if (screenshot != null)
        {
            using var overview = CaptureArea(Rectangle.Intersect(area, work));
            overview.Save(Path.ChangeExtension(screenshot, "overview.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        HotkeyInteractionCheck.CheckNavigation(hotkeys, null);
        decoration.PerformClick();
        var styles = Descendants(log.FindForm()!).OfType<SettingsStyleOption>().ToArray();
        Require(styles.Length == 3 && styles.Single(s => s.Checked).Style == SettingsEntryStyle.Brass, "初次进入装饰页选中黄铜齿轮");
        foreach (var option in styles.OrderBy(s => s.Style))
        {
            option.PerformClick();
            Wait(120);
            Require(option.Checked && log.Visible && new PreviewPreferences(key).EntryStyle == option.Style,
                $"切换并保存{option.Text}");
            Require(standard.Visible == (option.Style == SettingsEntryStyle.Standard) && gear.Visible != standard.Visible,
                "标题栏只出现一个入口");
            // 切到通用图标后，左上角的铜框和纸面都没有齿轮遮挡。
            if (wing != null && option.Style == SettingsEntryStyle.Standard) CheckWingPaper(wing);
            if (screenshot == null) continue;
            using var image = CaptureArea(Rectangle.Intersect(area, work));
            image.Save(Path.ChangeExtension(screenshot, option.Style + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        styles.Single(s => s.Style == SettingsEntryStyle.Paperclip).PerformClick();
        Require(Control.FromChildHandle(WindowFromPoint(log.PointToScreen(new(log.Width / 2, log.Height / 2)))) == log,
            "外侧页的活动日志真实可点击");
        window.Top = work.Top;
        Wait(100);
        Require(standard.Visible && !gear.Visible && log.FindForm() == (wing as Form ?? window), "贴顶只替换按钮");
        window.Bounds = original;
        back.PerformClick();
        Require(decoration.Visible && styles.All(s => s.IsDisposed), "返回总览时释放装饰页");
        controls.OfType<Button>().Single(b => b.Text == "登录凭据").PerformClick();
        var editor = Descendants(log.FindForm()!).OfType<InlineCredentialEditor>().Single();
        var name = Descendants(editor).OfType<TextBox>().Single(b => b.AccessibleName == "账户名");
        name.Text = "SideStageTest";
        window.Left = work.Right - window.Width;
        Wait(150);
        Require(tab.Visible && editor.FindForm() == window && name.Text == "SideStageTest", "靠右内展保留草稿");
        window.WindowState = FormWindowState.Maximized;
        Wait(200);
        Require(standard.Visible && tab.Visible && !gear.Visible, "最大化沿用内侧抽屉");
        window.WindowState = FormWindowState.Normal;
        window.Bounds = original;
        Wait(160);
        Require(gear.Visible && !standard.Visible && name.Text == "SideStageTest" && editor.FindForm() == (wing as Form ?? window),
            "还原位置和样式后沿用同一页");
        window.WindowState = FormWindowState.Minimized;
        Wait(160);
        Require(!gear.Visible && wing?.Visible != true, "最小化收起所有附属窗口");
        window.WindowState = FormWindowState.Normal;
        Wait(160);
        Require(gear.Visible && log.Visible && name.Text == "SideStageTest", "恢复后仍在原页");
        Click(gear);
        Wait(350);
        Require(editor.IsDisposed && !log.Visible && wing?.Visible != true, "关闭设置后释放凭据草稿");
        Click(gear);
        Wait(50);
        Click(gear);
        Wait(320);
        Require(!log.Visible && gear.Visible, "快速开合后入口仍可使用");
        var preview = controls.OfType<ChildSessionPreviewPanel>().Single();
        preview.SetPreviewState(RdpPreviewConnectionState.Connected, true, true, true);
        window.SwitchMainView(RdpPreviewConnectionState.Connected);
        Click(gear);
        Wait(300);
        window.Left = work.Right - window.Width;
        Wait(150);
        Require(tab.Visible && Control.FromChildHandle(WindowFromPoint(log.PointToScreen(new(log.Width / 2, log.Height / 2)))) == log,
            "模拟已连接时，从外转内的抽屉排在原生预览前面");
        window.SwitchMainView(RdpPreviewConnectionState.Disconnected);
    }

    /// <summary>检查外展侧栏的直边与圆弧，四边保留等宽暗线，纸面在内弧处收口。</summary>
    private static void CheckWingPaper(SettingsWing wing)
    {
        using var image = CaptureArea(wing.Bounds);
        int paper = wing.Controls[0].BackColor.ToArgb();
        int right = image.Width - 1, bottom = image.Height - 1;
        // 分别取暗边中间和纸面起点往里一个逻辑像素，防止暗边消失或变宽。
        foreach (var (offset, expected) in new[] { (1, BronzeWindowFrame.Recess.ToArgb()), (3, paper) })
        {
            int edge = wing.LogicalToDeviceUnits(BronzeWindowFrame.RimWidth + offset);
            Require(image.GetPixel(edge, bottom / 2).ToArgb() == expected &&
                image.GetPixel(right - edge, bottom / 2).ToArgb() == expected &&
                image.GetPixel(right / 2, edge).ToArgb() == expected &&
                image.GetPixel(right / 2, bottom - edge).ToArgb() == expected,
                $"外展侧栏四边在距边缘 {edge} 像素处颜色一致（{expected:X8}）");
        }

        // 沿同一条竖线跨过圆弧，避开抗锯齿过渡像素。
        int x = wing.LogicalToDeviceUnits(12);
        int outer = wing.LogicalToDeviceUnits(12), inner = wing.LogicalToDeviceUnits(22);
        foreach (int column in new[] { x, right - x })
        foreach (bool lower in new[] { false, true })
        {
            int top = lower ? bottom - outer : outer;
            int inside = lower ? bottom - inner : inner;
            Require(image.GetPixel(column, top).ToArgb() != paper &&
                image.GetPixel(column, inside).ToArgb() == paper, $"外展侧栏圆弧内外分色正确（{column}，{top}）");
        }
    }

    /// <summary>确认默认取消、目标变更、仅断开和成功注销都只触发对应动作。</summary>
    private static void CheckClose()
    {
        SessionId id = new(7);
        var active = (true, (SessionId?)id);
        List<SessionId> calls = [];
        static bool UnexpectedReminder(SessionId _) => throw new ApplicationException("意外出现后台子会话提醒");
        Require(PreviewClose.Confirm(() => (false, null), _ => throw new InvalidOperationException(), calls.Add, UnexpectedReminder), "没有子会话时首页直接关闭");
        Require(!PreviewClose.Confirm(() => active, _ => false, calls.Add, UnexpectedReminder), "取消保留连接");
        Require(PreviewClose.Confirm(() => (true, null), x => x == null, calls.Add, UnexpectedReminder), "保留未核验目标");
        int reads = 0;
        try
        {
            PreviewClose.Confirm(() => ++reads == 1 ? active : (true, new SessionId(8)),
                _ => true, calls.Add, UnexpectedReminder);
            throw new ApplicationException("目标变化时仍然关闭");
        }
        catch (InvalidOperationException) { }
        Require(calls.Count == 0 && PreviewClose.Confirm(() => active, target => target == id, calls.Add, UnexpectedReminder)
            && calls.SequenceEqual([id]), "只注销经两次核验的目标");
    }

    /// <summary>按下并释放图片中心，走真实鼠标消息路径。</summary>
    private static void Click(Control pin)
    {
        nint p = Pack(new Point(pin.Width / 2, pin.Height / 2));
        SendMessage(pin.Handle, 0x0201, 1, p);
        SendMessage(pin.Handle, 0x0202, 0, p);
    }

    /// <summary>枚举页面控件以检查用户真正可用的入口。</summary>
    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    /// <summary>把客户区坐标编码进 Windows 鼠标消息的两个有符号短整型字段。</summary>
    private static nint Pack(Point p) => (ushort)p.X | ((nint)(ushort)p.Y << 16);

    /// <summary>在验收线程中正常处理鼠标及动画计时器。</summary>
    private static void Wait(int milliseconds)
    {
        long end = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(8); }
    }

    /// <summary>带上操作名称，便于定位实际失败的交互。</summary>
    private static void Require(bool condition, string stage)
    {
        if (!condition) throw new InvalidOperationException($"设置交互验收失败：{stage}");
        Console.WriteLine($"通过：{stage}");
    }

    /// <summary>仅向验收宿主自己的控件发送点击和拖动消息。</summary>
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
