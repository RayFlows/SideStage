/*
 * 文件职责：分别验证独立本地窗口的鼠标捕获，以及已断开的子会话内的真实输入切换。
 * 验收边界：本地模式不访问凭据和子会话。联机模式只断开本测试建立的连接，不接管活动目标。
 */
using SideStage.Core.Platform.Windows;
using SideStage.Core.Sessions;
using SideStage.Windows.Platform.Windows;
using SideStage.Windows.RemoteDesktop;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using SideStage.Input;

namespace SideStage.App.FrameCheck;

internal static partial class LiveInputSwitchCheck
{
    /// <summary>承接真实按键，但不让测试窗在单独松开 Alt 时进入系统菜单的模态消息循环。</summary>
    private sealed class CaptureWindow : Form
    {
        /// <summary>只拦截当前测试窗的激活菜单命令，保留原始按键消息和系统 Alt 状态。</summary>
        protected override void WndProc(ref Message message)
        {
            const int systemCommand = 0x0112, keyMenu = 0xf100;
            if (message.Msg == systemCommand && (message.WParam & 0xfff0) == keyMenu)
            {
                Console.WriteLine("测试窗收到 Alt 激活菜单命令，继续验证重新捕获。");
                message.Result = 0;
                return;
            }
            base.WndProc(ref message);
        }
    }

    /// <summary>在独立的前台窗体验证窗口内移动、滚动裁切及真实 Alt 的临时释放，结束后归还原光标。</summary>
    internal static int CheckWindowCapture()
    {
        Point saved = Cursor.Position;
        Rectangle originalClip = Cursor.Clip;
        using var window = new CaptureWindow { StartPosition = FormStartPosition.CenterScreen, ClientSize = new(420, 320) };
        using var viewport = new Panel { Bounds = new(40, 35, 240, 160) };
        using var preview = new Panel { Bounds = new(-50, -30, 420, 260) };
        using var capture = new PreviewMouseCapture();
        window.Controls.Add(viewport);
        viewport.Controls.Add(preview);
        window.Show();
        Program.SetForegroundWindow(window.Handle);
        window.Activate();
        Application.DoEvents();
        try
        {
            if (!PreviewInputFocus.Inside(window, window) || PreviewMouseCapture.AltDown)
                throw new InvalidOperationException("测试窗口需要前台焦点且 Alt 未按下，才能投递验收输入。");
            Rectangle visible = viewport.RectangleToScreen(viewport.ClientRectangle);
            Point inside = new(visible.Left + 22, visible.Top + 17);
            Point outside = new(visible.Left - 8, visible.Bottom - 20);
            MovePointer(inside);
            if (Cursor.Position != inside) throw new InvalidOperationException($"验收鼠标未到达起点，位置={Cursor.Position}。");
            capture.Start(window, preview);
            if (Cursor.Clip != visible || Cursor.Position != inside)
                throw new InvalidOperationException($"预期范围={visible}，可见={PreviewMouseCapture.VisibleBounds(preview)}，实际={Cursor.Clip}，原范围={originalClip}，预期位置={inside}，实际={Cursor.Position}，Alt={PreviewMouseCapture.AltDown}。");
            MovePointer(outside);
            if (Cursor.Position != new Point(visible.Left, outside.Y)) throw new InvalidOperationException("未在可见画面边界止步。");
            Point anchor = new(visible.Left + 125, visible.Top + 73);
            capture.Start(window, preview, anchor);
            MovePointer(new Point(visible.Right - 1, anchor.Y));
            if (Cursor.Position != anchor) throw new InvalidOperationException("向右转向后指针离开了游戏锁点。");
            capture.Start(window, preview);
            if (Cursor.Position != anchor || Cursor.Clip != visible) throw new InvalidOperationException("进入菜单后指针未从锁点放开。");
            MovePointer(inside);
            capture.Start(window, preview);
            if (Cursor.Position != inside) throw new InvalidOperationException("菜单中的自由指针被拉回锁点。");
            if (!PreviewInputFocus.Inside(window, window) || PreviewMouseCapture.AltDown)
                throw new InvalidOperationException("测试窗口未获得焦点，或 Alt 已经按下。");
            Console.WriteLine("边界、锁点和自由指针已验证，开始测试 Alt 临时释放。");
            KeyEvent(Keys.LMenu, false);
            try
            {
                if (!SpinWait.SpinUntil(() => PreviewMouseCapture.AltDown, 500)) throw new InvalidOperationException("未读到 Alt。");
                capture.Start(window, preview);
                if (Cursor.Clip != originalClip) throw new InvalidOperationException("按下 Alt 后未归还原范围。");
                MovePointer(outside);
            }
            finally { KeyEvent(Keys.LMenu, true); }
            if (!SpinWait.SpinUntil(() => !PreviewMouseCapture.AltDown, 500)) throw new InvalidOperationException("未读到 Alt 松开。");
            capture.Start(window, preview);
            if (Cursor.Clip != originalClip || Cursor.Position != outside) throw new InvalidOperationException("在窗口外松开 Alt 后光标被拉回。");
            MovePointer(inside);
            capture.Start(window, preview);
            if (Cursor.Clip != visible) throw new InvalidOperationException("返回画面后未恢复捕获。");
            viewport.Width -= 60;
            capture.Start(window, preview);
            if (Cursor.Clip != viewport.RectangleToScreen(viewport.ClientRectangle)) throw new InvalidOperationException("尺寸改变后仍使用旧范围。");
            Console.WriteLine("已验证原地捕获、可见画面边界、Alt 临时释放、窗口外松手、返回画面和尺寸变化。");
            return 0;
        }
        finally
        {
            capture.Dispose();
            Cursor.Position = saved;
        }
    }

    /// <summary>经系统输入队列移动到虚拟桌面像素中心，确保裁切使用的最近物理位置也更新。</summary>
    private static void MovePointer(Point point)
    {
        Rectangle desktop = SystemInformation.VirtualScreen;
        MouseEvent input = new()
        {
            X = (int)(((long)(point.X - desktop.Left) * 65536 + 32768) / desktop.Width),
            Y = (int)(((long)(point.Y - desktop.Top) * 65536 + 32768) / desktop.Height),
            Flags = 0xC001 // MOUSEEVENTF_MOVE | MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE
        };
        if (SendInput(1, ref input, 40) != 1) throw new InvalidOperationException("无法投递验收位移。");
        // Windows 仍需向窗口分派命中测试与移动消息，再读取经过边界裁切的最终位置。
        long deadline = Environment.TickCount64 + 120;
        do { Application.DoEvents(); Thread.Sleep(5); } while (Environment.TickCount64 < deadline);
    }

    /// <summary>从实际侧栏热切换并验证焦点、光标释放和子会话编号，最后断开测试连接。</summary>
    internal static int Run()
    {
        var target = new WindowsSessionInspector().TryGetChildSession();
        if (target?.ConnectionState != SessionConnectionState.Disconnected)
            throw new InvalidOperationException($"需要已断开的原子会话，当前状态 {target?.ConnectionState}。");
        var store = new WindowsChildSessionCredentialStore();
        using var credentials = store.Read();
        if (credentials is null) throw new InvalidOperationException("验收需要已保存的本机登录凭据。");
        string key = $@"Software\SideStage.FrameCheck\{Guid.NewGuid():N}";
        var pref = new PreviewPreferences(key);
        pref.SaveOpenSettingsKey(SettingsHotkey.Default);
        using var window = new ParchmentPreviewForm(store, Path.Combine(Path.GetTempPath(), "SideStage.FrameCheck", Guid.NewGuid().ToString("N")),
            settingsKey: key) { SettingsWorkArea = Program.RightEdge };
        var controls = Descendants(window).ToArray();
        var preview = controls.OfType<ChildSessionPreviewPanel>().Single().PreviewControl;
        var mouse = controls.OfType<CheckBox>().Single(c => c.Text == "游戏鼠标模式（实验版）");
        var log = controls.OfType<ActivityLogView>().Single();
        var collapse = controls.OfType<DrawerCollapseTab>().Single();
        var hotkeyEntry = controls.OfType<SettingsActionRow>().Single(c => c.Text == "全局快捷键设置");
        int result = 1;
        window.Shown += async (_, _) =>
        {
            try
            {
                preview.ReconnectPreview(target.Id, credentials);
                await WaitAsync(() => preview.LoginCompleted && preview.Enabled &&
                    new WindowsSessionInspector().TryGetChildSession()?.IsDesktopReady == true);
                var session = preview.VerifyConnectedChildSession();
                Console.WriteLine($"已连接既有子会话 {session.Id}。");
                await WaitAsync(() => preview.LoginCompleted && preview.Enabled && mouse.Enabled);
                for (int i = 0; i < 2; i++)
                {
                    mouse.Checked = true;
                    await WaitAsync(() => log.Text.Split("游戏鼠标模式已开启").Length > i + 1 || !mouse.Checked);
                    if (!mouse.Checked) throw new InvalidOperationException(log.Lines.LastOrDefault());
                    mouse.Checked = false;
                }
                if (preview.VerifyConnectedChildSession().Id != target.Id || preview.DisconnectReason.HasValue)
                    throw new InvalidOperationException("切换期间连接发生变化。");
                Console.WriteLine("同一连接已连续两次开启及关闭代理，子会话接收输入。");
                mouse.Checked = true;
                await WaitAsync(() => log.Text.Split("游戏鼠标模式已开启").Length > 3);
                Program.SetForegroundWindow(window.Handle);
                window.Activate();
                preview.Focus();
                await WaitAsync(() => PreviewInputFocus.Inside(window, preview));
                Rectangle visible = PreviewMouseCapture.VisibleBounds(preview);
                Cursor.Position = new Point(visible.Left + visible.Width / 2, visible.Top + visible.Height / 2);
                await WaitAsync(() => Cursor.Clip == visible);
                var relay = window.MouseRelay ?? throw new InvalidOperationException("画面已锁定，但当前鼠标通道不存在。");
                long before = relay.AcceptedMoves + relay.NativePointerMoves;
                MouseEvent input = new() { X = 9, Y = -5, Flags = 1 };
                if (SendInput(1, ref input, 40) != 1) throw new InvalidOperationException("未能投递验收用的非零位移。");
                await WaitAsync(() => relay.AcceptedMoves + relay.NativePointerMoves > before);
                Console.WriteLine("子会话已按当前指针状态处理位移并返回回执。");
                using (var other = new Form { Text = "焦点验收" })
                {
                    other.Show();
                    other.Activate();
                    await WaitAsync(() => !PreviewInputFocus.Inside(window, preview) && Cursor.Clip != visible);
                }
                window.Activate();
                preview.Focus();
                await WaitAsync(() => Cursor.Clip == visible);
                await WaitAsync(() => window.RegisteredChildShortcuts.Contains(SettingsHotkey.Default));
                await PressShortcutAsync(() => PreviewInputFocus.Inside(window, preview), Keys.LControlKey, Keys.LMenu, Keys.S);
                await WaitAsync(() => collapse.Visible && Cursor.Clip != visible);
                Console.WriteLine("默认组合从真实 RDP 画面打开侧栏，切出窗口与按住 Alt 均归还光标。");

                hotkeyEntry.PerformClick();
                var hotkey = Descendants(window).OfType<Button>().Single(c => c.AccessibleName == "打开高级设置的快捷键");
                hotkey.PerformClick();
                await PressShortcutAsync(() => hotkey.ContainsFocus, Keys.LControlKey, Keys.LMenu, Keys.LShiftKey, Keys.F9);
                await WaitAsync(() => window.RegisteredChildShortcuts.Contains(Keys.Control | Keys.Alt | Keys.Shift | Keys.F9));
                mouse.Checked = false;
                await ClickCollapseAsync(collapse);
                await WaitAsync(() => !collapse.Visible && PreviewInputFocus.Inside(window, preview) && Cursor.Clip != visible);
                await PressShortcutAsync(() => PreviewInputFocus.Inside(window, preview), Keys.LControlKey, Keys.LMenu, Keys.LShiftKey, Keys.F9);
                await WaitAsync(() => collapse.Visible && Cursor.Clip != visible);
                Console.WriteLine("在线改键后，普通鼠标模式下也能从实际画面打开设置。");
                mouse.Checked = true;
                mouse.Checked = false;
                mouse.Checked = true;
                await WaitAsync(() => log.Text.Split("游戏鼠标模式已开启").Length > 4);
                mouse.Checked = false;
                if (preview.VerifyConnectedChildSession().Id != target.Id || preview.DisconnectReason.HasValue)
                    throw new InvalidOperationException("改键或快速切换后原连接发生变化。");
                result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error.ToString()); }
            finally
            {
                if (preview.GetConnectionState() != RdpPreviewConnectionState.Disconnected) preview.DisconnectPreview();
                await WaitAsync(() => preview.GetConnectionState() == RdpPreviewConnectionState.Disconnected);
                Application.ExitThread();
            }
        };
        Application.Run(window);
        Registry.CurrentUser.DeleteSubKey(key, false);
        return result;
    }

    /// <summary>等待界面线程分派 ActiveX 和 Windows 消息，超时错误保留具体等待位置。</summary>
    private static async Task WaitAsync(Func<bool> ready, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ready))] string? step = null)
    {
        long deadline = Environment.TickCount64 + 12000;
        while (!ready())
        {
            if (Environment.TickCount64 >= deadline) throw new TimeoutException(step);
            await Task.Delay(35);
        }
    }

    /// <summary>找到真实界面上的会话控制、输入开关及侧栏，不触碰其他窗口。</summary>
    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(Descendants).Prepend(root);

    /// <summary>在实际预览焦点内按下已注册的测试组合，分派各个按键消息，最后释放本次按下的键。</summary>
    private static async Task PressShortcutAsync(Func<bool> targetFocused, params Keys[] keys)
    {
        var held = new Stack<Keys>();
        try
        {
            foreach (var key in keys)
            {
                if (!targetFocused()) throw new InvalidOperationException("目标控件已失去焦点。");
                await Task.Run(() => KeyEvent(key, false));
                held.Push(key);
                await Task.Delay(50);
            }
        }
        finally
        {
            while (held.TryPop(out var key)) { await Task.Run(() => KeyEvent(key, true)); await Task.Delay(25); }
        }
    }

    /// <summary>投递带扫描码的键盘输入，经过与物理键盘一致的系统快捷键与 RDP 路由。</summary>
    private static void KeyEvent(Keys key, bool up)
    {
        KeyInput input = new() { Type = 1, VirtualKey = (ushort)key, Scan = (ushort)MapVirtualKeyW((uint)key, 0), Flags = up ? 2u : 0u };
        if (SendInput(1, ref input, 40) != 1) throw new InvalidOperationException("Windows 没有接收测试按键。");
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct KeyInput
    {
        [FieldOffset(0)] internal int Type;
        [FieldOffset(8)] internal ushort VirtualKey;
        [FieldOffset(10)] internal ushort Scan;
        [FieldOffset(12)] internal uint Flags;
    }
    /// <summary>发送测试夹具构造的一个键盘事件。</summary>
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref KeyInput input, int size);
    /// <summary>将测试组合中的虚拟键转换为本键盘布局的扫描码。</summary>
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mode);

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct MouseEvent
    {
        [FieldOffset(8)] internal int X;
        [FieldOffset(12)] internal int Y;
        [FieldOffset(16)] internal uint MouseData;
        [FieldOffset(20)] internal uint Flags;
    }
    /// <summary>从主桌面输入路径投递测试位移，不直接调用代理。</summary>
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref MouseEvent input, int size);

    /// <summary>经系统输入点击可见的侧栏把手，只有鼠标命中测试控件时才允许投递。</summary>
    private static async Task ClickCollapseAsync(Button tab)
    {
        var point = tab.PointToScreen(new Point(tab.Width / 2, tab.Height / 2));
        Cursor.Position = point;
        await WaitAsync(() => WindowFromPoint(point) == tab.Handle);
        MouseEvent input = new() { Flags = 2 };
        if (SendInput(1, ref input, 40) != 1) throw new InvalidOperationException("鼠标无法按下侧栏把手。");
        try { await Task.Delay(60); }
        finally
        {
            input.Flags = 4;
            SendInput(1, ref input, 40);
        }
    }
    /// <summary>核对当前屏幕坐标没有被其他窗口遮挡。</summary>
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);

}
