/*
 * 文件职责：在交互式桌面验证全局按键能够唤起真正的高级设置侧栏。
 * 验收范围：在测试窗体内完成改键，再由另一个前台窗口触发 Windows 快捷键；
 * 两种最小化路径均使用原应用窗口，子会话状态由夹具提供。
 */
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SideStage.Windows.Platform.Windows;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App.FrameCheck;

internal static class HotkeyInteractionCheck
{
    /// <summary>在专用偏好键和虚构凭据项下运行界面，不写入用户实际配置。</summary>
    internal static int Run(string? image = null)
    {
        string id = Guid.NewGuid().ToString("N");
        string key = $@"Software\SideStage.FrameCheck\{id}";
        try
        {
            var preferences = new PreviewPreferences(key);
            const Keys chord = Keys.Control | Keys.Alt | Keys.Shift | Keys.F9;
            preferences.SaveOpenSettingsKey(image == null ? Keys.None : chord);
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(id),
                Path.Combine(Path.GetTempPath(), "SideStage.FrameCheck", id), pollSessions: false,
                sessionInspector: new Program.FirstUseSessions(), updatePreferenceKey: key);
            using var other = new Form { Text = "SideStage 快捷键验收" };
            window.Show();
            Program.Settle();
            var all = ControlsOf(window).ToArray();
            var gear = all.OfType<Button>().Single(button => button.Text == "高级设置");
            var row = all.OfType<Button>().Single(button => button.AccessibleName == "打开高级设置的快捷键");
            gear.PerformClick();
            if (image != null)
            {
                // 外观验收从已有偏好加载四键组合，不需要占用前台或向桌面发送按键。
                CheckValuePlacement(row, image);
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
                if (window.WindowState == FormWindowState.Minimized || !row.Visible || !IsWindowVisible(window.Handle))
                    throw new InvalidOperationException($"全局快捷键未从{(connected ? "后台预览" : "普通最小化")}打开设置。");
                // 已经打开时再次触发仍应保留侧栏。
                other.Activate();
                SendToTestWindow(other, "^%+{F9}");
                if (!row.Visible) throw new InvalidOperationException("重复触发意外关闭了设置。");
            }
            Console.WriteLine("全局快捷键验收通过：录入、普通最小化、后台预览、重复触发。");
            return 0;
        }
        finally { Registry.CurrentUser.DeleteSubKey(key, false); }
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
