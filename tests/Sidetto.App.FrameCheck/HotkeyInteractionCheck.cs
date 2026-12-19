/*
 * 文件职责：在交互式桌面验证全局按键能够唤起真正的高级设置侧栏。
 * 验收范围：在测试窗体内完成改键，再由另一个前台窗口触发 Windows 快捷键；
 * 两种最小化路径均使用原应用窗口，子会话状态由夹具提供。
 */
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Sidetto.Windows.Platform.Windows;
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.App.FrameCheck;

internal static class HotkeyInteractionCheck
{
    /// <summary>在专用偏好键和虚构凭据项下运行界面，不写入用户实际配置。</summary>
    internal static int Run(string? image = null)
    {
        string id = Guid.NewGuid().ToString("N");
        string key = $@"Software\Sidetto.FrameCheck\{id}";
        try
        {
            var preferences = new PreviewPreferences(key);
            const Keys chord = Keys.Control | Keys.Alt | Keys.Shift | Keys.F9;
            preferences.SaveOpenSettingsKey(image == null ? Keys.None : chord);
            bool outside = false;
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(id),
                Path.Combine(Path.GetTempPath(), "Sidetto.FrameCheck", id), pollSessions: false,
                sessionInspector: new Program.FirstUseSessions(), settingsKey: key)
            {
                SettingsWorkArea = bounds => outside ? Rectangle.Inflate(bounds, bounds.Width, 0) : Program.RightEdge(bounds)
            };
            using var other = new Form { Text = "Sidetto 快捷键验收" };
            window.Show();
            Program.Settle();
            var all = ControlsOf(window).ToArray();
            var gear = all.OfType<Button>().Single(button => button.Text == "高级设置");
            var entry = all.OfType<SettingsActionRow>().Single(button => button.Text == "全局快捷键设置");
            gear.PerformClick();
            CheckNavigation(entry, image);
            entry.PerformClick();
            var row = ControlsOf(window).OfType<Button>().Single(button => button.AccessibleName == "打开高级设置的快捷键");
            if (image != null)
            {
                // 使用已保存的四键组合，模拟录入中收起侧栏，再给外展页留出空间。
                CheckValuePlacement(row, image);
                row.PerformClick();
                gear.PerformClick();
                outside = true;
                gear.PerformClick();
                Program.Settle(300);
                if (!row.IsDisposed || entry.FindForm() is not SettingsWing wing || !entry.Visible)
                    throw new InvalidOperationException("收起后重新打开外展侧栏时未回到总览。");
                CheckNavigation(entry, null);
                all.OfType<SettingsActionRow>().Single(b => b.Text == "装饰").PerformClick();
                if (ControlsOf(wing).OfType<SettingsStyleOption>().Count(c => c.Visible) != 3)
                    throw new InvalidOperationException("从快捷键页返回后无法进入装饰页。");
                Console.WriteLine("内外侧栏验收通过：入口顺序、快捷键排版、取消录入、返回、收起后重开、进入装饰。");
                return 0;
            }
            row.PerformClick();
            window.Activate();
            SendToTestWindow(window, "^%+{F9}");
            if (new PreviewPreferences(key).OpenSettingsKey != (Keys.Control | Keys.Alt | Keys.Shift | Keys.F9))
                throw new InvalidOperationException("设置行没有录入实际按下的组合键。");
            CheckValuePlacement(row, null);

            other.Show();
            foreach (bool connected in new[] { false, true })
            {
                gear.PerformClick();
                window.SwitchMainView(connected ? RdpPreviewConnectionState.Connecting : RdpPreviewConnectionState.Disconnected);
                SendMessageW(window.Handle, 0x0112, 0xf020, 0); // SC_MINIMIZE
                other.Activate();
                SendToTestWindow(other, "^%+{F9}");
                if (window.WindowState == FormWindowState.Minimized || !entry.Visible || !IsWindowVisible(window.Handle))
                    throw new InvalidOperationException($"全局快捷键未从{(connected ? "后台预览" : "普通最小化")}打开设置。");
                // 已经打开时再次触发仍应保留当前子页。
                entry.PerformClick();
                var activeRow = ControlsOf(window).OfType<Button>().Single(button => button.AccessibleName == "打开高级设置的快捷键");
                other.Activate();
                SendToTestWindow(other, "^%+{F9}");
                if (!activeRow.Visible) throw new InvalidOperationException("重复触发意外关闭了快捷键子页。");
            }
            Console.WriteLine("全局快捷键验收通过：录入、普通最小化、后台预览、重复触发。");
            return 0;
        }
        finally { Registry.CurrentUser.DeleteSubKey(key, false); }
    }

    /// <summary>内外侧栏共用这一条路径。核对入口顺序、延迟加载、取消录入和返回后的焦点。</summary>
    internal static void CheckNavigation(SettingsActionRow entry, string? image)
    {
        var host = entry.FindForm()!;
        var controls = ControlsOf(host).ToArray();
        var back = controls.OfType<Button>().Single(b => b.AccessibleName == "返回高级设置");
        var note = controls.OfType<Label>().Single(c => c.Text == "建议开启，否则某些功能无法使用。");
        var remote = controls.OfType<SettingsActionRow>().Single(c => c.Text == "远程连接与主桌面");
        var assistant = controls.OfType<SettingsActionRow>().Single(c => c.Text == "子会话助手");
        var decoration = controls.OfType<SettingsActionRow>().Single(c => c.Text == "装饰");
        var updates = controls.OfType<SettingsSwitch>().Single(c => c.Text == "启动时检查更新");
        if (entry.Parent != remote.Parent || remote.Parent != assistant.Parent || assistant.Parent != decoration.Parent ||
            entry.Bottom != remote.Top || remote.Bottom != assistant.Top || assistant.Bottom != decoration.Top ||
            note.PointToScreen(new(0, note.Height)).Y > entry.PointToScreen(Point.Empty).Y ||
            decoration.PointToScreen(new(0, decoration.Height)).Y > updates.PointToScreen(Point.Empty).Y ||
            controls.Any(c => c.AccessibleName == "打开高级设置的快捷键"))
            throw new InvalidOperationException("管理员权限说明与更新设置之间应依次显示快捷键、远程连接与主桌面、子会话助手、装饰四个入口。");

        var viewport = controls.OfType<Panel>().Single(c => c.AutoScroll && c.Contains(entry));
        viewport.ScrollControlIntoView(updates);
        viewport.ScrollControlIntoView(entry);
        var offset = viewport.AutoScrollPosition;
        if (image != null) SaveControl(viewport, Path.ChangeExtension(image, "overview.png"));
        entry.PerformClick();
        var rows = ControlsOf(host).OfType<SettingsActionRow>()
            .Where(c => c.Visible && c.AccessibleName?.EndsWith("的快捷键") == true).OrderBy(c => c.Top).ToArray();
        if (!back.Visible || !controls.OfType<Label>().Any(c => c.Visible && c.Text == entry.Text) ||
            !rows.Select(c => c.Text).SequenceEqual(["打开高级设置", "切换观看模式", "切换游戏鼠标"]))
            throw new InvalidOperationException("快捷键子页未显示返回按钮、标题或三项改键操作。");
        if (image != null) SaveControl(rows[0].Parent!, Path.ChangeExtension(image, "group.png"));
        rows[0].PerformClick();
        if (rows[0].AccessibleDescription?.StartsWith("请按下新快捷键") != true)
            throw new InvalidOperationException("点击快捷键行未进入录入状态。");
        back.PerformClick();
        if (!entry.ContainsFocus || rows.Any(c => !c.IsDisposed) || viewport.AutoScrollPosition != offset)
            throw new InvalidOperationException("返回后应释放录入行，并保留入口焦点和总览滚动位置。");
    }

    /// <summary>只绘制测试控件，保留当前字号和滚动位置，便于复核两级设置的排版。</summary>
    private static void SaveControl(Control control, string path)
    {
        using Bitmap bitmap = new(control.Width, control.Height);
        control.DrawToBitmap(bitmap, control.ClientRectangle);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>绘制真实按钮，用强调色文字的像素范围检查行尾对齐和留白。可输出该状态供人工复核。</summary>
    private static void CheckValuePlacement(Button row, string? image)
    {
        using var bitmap = new Bitmap(row.Width, row.Height);
        row.DrawToBitmap(bitmap, row.ClientRectangle);
        if (image != null) bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Png);
        int left = row.Width, right = -1;
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            Color pixel = bitmap.GetPixel(x, y);
            if (pixel.ToArgb() != PaperFieldSurface.EditableInk.ToArgb()) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        var content = PaperFieldSurface.Content(row);
        int labelWidth = TextRenderer.MeasureText(row.Text, row.Font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        if (left < content.Left + labelWidth || right < content.Right - row.LogicalToDeviceUnits(4) || right >= content.Right)
            throw new InvalidOperationException("快捷键强调色文字未贴齐行尾内沿，或与功能名称重叠。");
    }

    /// <summary>仅在自有测试窗已处于前台时发送测试按键，随后让系统处理 WM_HOTKEY 消息。</summary>
    private static void SendToTestWindow(Form target, string keys)
    {
        Program.Settle();
        if (GetForegroundWindow() != target.Handle) throw new InvalidOperationException("测试窗未处于前台，取消按键验收。");
        SendKeys.SendWait(keys);
        Program.Settle();
    }

    /// <summary>枚举现有界面控件，使用用户可见的入口触发设置及录入。</summary>
    private static IEnumerable<Control> ControlsOf(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control descendant in ControlsOf(child)) yield return descendant;
        }
    }

    /// <summary>同步模拟本窗口系统菜单的最小化请求。</summary>
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint msg, nint w, nint l);
    /// <summary>读取当前前台接收键盘输入的顶层窗口。</summary>
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    /// <summary>检查隐藏宿主是否已实际恢复可见。</summary>
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
}
