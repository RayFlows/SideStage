/*
 * 文件职责：通过本机真实 RDP 画面核对观看模式的输入、快捷键、提示和同一子会话的重连。
 * 输入边界：先核对连接和测试窗色块，再向前台测试窗口投递 F8、滚轮、左右键和已注册的快捷键。
 * 退出约定：只回收本次启动的色块窗口，断开预览并保留子会话。用户的偏好和凭据保持原样。
 */
using Microsoft.Win32;
using SideStage.Core.Platform.Windows;
using SideStage.Core.Processes;
using SideStage.Core.Sessions;
using SideStage.Input;
using SideStage.Windows.Platform.Windows;
using SideStage.Windows.Processes;
using SideStage.Windows.RemoteDesktop;
using System.Runtime.InteropServices;

namespace SideStage.App.FrameCheck;

internal static partial class LiveInputSwitchCheck
{
    /// <summary>无编号时仅允许首次连接。复测时必须指定已断开的子会话编号。</summary>
    internal static int RunWatch(SessionId? expected)
    {
        var inspector = new WindowsSessionInspector();
        var store = new WindowsChildSessionCredentialStore();
        if (!inspector.IsChildSessionsEnabled() || !store.HasSavedCredentials() || !inspector.GetCurrentSession().IsDesktopReady)
            throw new InvalidOperationException("请先启用子会话、保存本机凭据并解锁主桌面。");
        var id = Guid.NewGuid().ToString("N");
        var path = $@"Software\SideStage.FrameCheck\{id}";
        using var pointer = new TestPointer();
        int result = 1;
        try
        {
            using var window = new ParchmentPreviewForm(store, Path.Combine(Path.GetTempPath(), "SideStage.FrameCheck", id),
                settingsKey: path) { TopMost = true };
            var preview = Descendants(window).OfType<ChildSessionPreviewControl>().Single();
            window.Shown += async (_, _) =>
            {
                try
                {
                    // 第一轮把窗口靠右，确保按快捷键打开的是内侧设置页。
                    window.Left = Screen.FromControl(window).WorkingArea.Right - window.Width;
                    await pointer.ActivateAsync(window);
                    var session = await ConnectWatchAsync(preview, store, expected);
                    await CheckWatchAsync(window, preview, store, session, path, pointer);
                    result = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    Console.Error.WriteLine($"输入状态：{preview.LastInputBlockFailure ?? "无错误"}，连接状态：{preview.GetConnectionState()}。");
                }
                finally
                {
                    try { await DisconnectWatchAsync(preview); }
                    catch (Exception error) { result = 1; Console.Error.WriteLine(error); }
                    Application.ExitThread();
                }
            };
            Application.Run(window);
            return result;
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(path, false);
        }
    }

    /// <summary>只移动到验收窗口内。用户接手鼠标后保留新的位置。</summary>
    private sealed class TestPointer : IDisposable
    {
        private readonly Point _original = Cursor.Position;
        private Point? _last;

        /// <summary>后台终端启动的窗口可能只显示在最上层。先核对标题栏归属再激活，连接前完成前台检查。</summary>
        internal async Task ActivateAsync(Form window)
        {
            await Task.Yield();
            Program.SetForegroundWindow(window.Handle);
            window.Activate();
            if (GetForegroundWindow() != window.Handle)
            {
                Point title = window.PointToScreen(new Point(window.Width / 2, window.Padding.Top / 2));
                if (WindowFromPoint(title) != window.Handle)
                    throw new InvalidOperationException("验收标题栏被遮挡，已取消连接。");
                Move(title);
                if (Cursor.Position != title || WindowFromPoint(title) != window.Handle)
                    throw new InvalidOperationException("光标未停在测试窗标题栏，已取消连接。");
                Click();
            }
            await WaitAsync(() => GetForegroundWindow() == window.Handle);
        }

        /// <summary>让 Windows 完成光标移动，投递前由调用方复核实际命中位置。</summary>
        internal void Move(Point point)
        {
            _last = point;
            MovePointer(point);
        }

        /// <summary>不在按下和抬起之间切换窗口。</summary>
        internal static void Click()
        {
            MouseEvent input = new() { Flags = 2 | 4 };
            if (SendInput(1, ref input, 40) != 1) throw new InvalidOperationException("Windows 未接收鼠标点击。");
        }

        /// <summary>每次投递前核对指针实际命中的控件。弹出提示后，后续点击不能落在提示按钮上。</summary>
        internal static void SendMouseSample(Control receiver, Point point, uint flags, uint data = 0)
        {
            Point cursor = Cursor.Position;
            nint hit = WindowFromPoint(cursor);
            if (!PreviewInputFocus.Inside(receiver.FindForm()!, receiver) ||
                (hit != receiver.Handle && !IsChild(receiver.Handle, hit)) ||
                Math.Abs(cursor.X - point.X) > 4 || Math.Abs(cursor.Y - point.Y) > 4)
                throw new InvalidOperationException("鼠标已离开验收画面或窗口失去焦点。");
            MouseEvent input = new() { Flags = flags, MouseData = data };
            if (SendInput(1, ref input, 40) != 1) throw new InvalidOperationException("Windows 未接收鼠标样本。");
        }

        /// <summary>只在光标仍停在最后一次验收位置时归还。</summary>
        public void Dispose()
        {
            if (Cursor.Position == _last) Cursor.Position = _original;
        }
    }

    /// <summary>提交凭据前再检查一次目标，等待 Windows 和 ActiveX 同时报告可用。</summary>
    private static async Task<SessionId> ConnectWatchAsync(ChildSessionPreviewControl preview,
        WindowsChildSessionCredentialStore store, SessionId? expected)
    {
        var current = new WindowsSessionInspector().TryGetChildSession();
        if (current?.Id != expected || current is { ConnectionState: not SessionConnectionState.Disconnected })
            throw new InvalidOperationException("子会话已在使用或编号发生变化，已取消验收。");
        using var credentials = store.Read() ?? throw new InvalidOperationException("本机未保存登录凭据。");
        var session = await preview.ConnectAndVerifyAsync(expected, credentials: credentials);
        Console.WriteLine($"已核验子会话 {session.Id.Value}。");
        await WaitAsync(() => preview.LoginCompleted && preview.Enabled);
        return session.Id;
    }

    /// <summary>等待断开事件与 Windows 会话状态同步，保留原会话供下一次连接。</summary>
    private static async Task DisconnectWatchAsync(ChildSessionPreviewControl preview, ParchmentPreviewForm? window = null)
    {
        if (preview.GetConnectionState() == RdpPreviewConnectionState.Disconnected) return;
        preview.DisconnectPreview();
        // 主窗的断开按钮会立即刷新。主动覆盖 ActiveX 仍报告已连接、原生输入窗口已撤销的时段。
        window?.SwitchMainView(preview.GetConnectionState());
        await WaitAsync(() => preview.GetConnectionState() == RdpPreviewConnectionState.Disconnected &&
            !preview.DisconnectPending && !preview.LoginCompleted);
        await WaitAsync(() => new WindowsSessionInspector().TryGetChildSession()?.ConnectionState == SessionConnectionState.Disconnected);
        Console.WriteLine("预览已断开，子会话已保留。");
    }

    /// <summary>由子会话收到的实际消息判断是否漏过输入，同时以交替的颜色确认画面仍在刷新。</summary>
    private static async Task CheckWatchAsync(ParchmentPreviewForm window, ChildSessionPreviewControl preview,
        WindowsChildSessionCredentialStore store, SessionId session, string path, TestPointer pointer)
    {
        var controls = Descendants(window).ToArray();
        var mouse = controls.OfType<SettingsSwitch>().Single(c => c.Text == "游戏鼠标模式（实验版）");
        var watch = controls.OfType<SettingsSwitch>().Single(c => c.Text == "观看模式");
        var shield = controls.OfType<WatchSurface>().Single();
        var log = controls.OfType<ActivityLogView>().Single();
        var tab = controls.OfType<DrawerCollapseTab>().Single();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var request = new ChildProcessStartRequest(Environment.ProcessPath!, ["--watch-target", session.Value.ToString()]);
        using var target = await new WindowsChildSessionProcessLauncher().StartAsync(session, request, timeout.Token);
        try
        {
            if (GetForegroundWindow() != window.Handle)
                throw new InvalidOperationException("连接期间主窗口已失去前台焦点，取消输入。");
            preview.Focus();
            await WaitAsync(() => watch.Enabled && window.RegisteredChildShortcuts.Contains(SettingsHotkey.Default) &&
                window.RegisteredChildShortcuts.Contains(SettingsHotkey.WatchModeDefault) &&
                window.RegisteredChildShortcuts.Contains(SettingsHotkey.GameMouseDefault));
            Console.WriteLine("设置、观看模式、游戏鼠标的快捷键均已在本机和子会话注册。");
            await WaitForFramesAsync(preview, 0);
            await SendSampleAsync(window, preview, preview, 0, pointer);
            await WaitForFramesAsync(preview, 1);
            Console.WriteLine("控制模式下 F8、滚轮、右键和左键各送达一次。");

            int changes = 0;
            mouse.CheckedChanged += (_, _) => Console.WriteLine($"游戏鼠标第 {++changes} 次切换为 {mouse.Checked}。");
            for (int i = 0; i < 5; i++)
            {
                await PressModeAsync(window, preview, Keys.S);
                await WaitAsync(() => tab.Visible);
                tab.PerformClick();
                // 轮流覆盖收起当下和键盘交回 RDP 后的第一组输入。两种情况都不等待新画面。
                bool immediate = i % 2 == 0;
                if (!immediate) await WaitAsync(() => PreviewInputFocus.Inside(window, preview));
                if (tab.Visible || (!window.Focused && !PreviewInputFocus.Inside(window, preview)))
                    throw new InvalidOperationException("收起侧栏后焦点未回到主窗或远程画面。");
                if (ReadSignal(preview, 1) == 0) throw new InvalidOperationException("收起设置后验收画面不可见。");
                await PressModeAsync(window, immediate ? window : preview, Keys.G);
                bool enabled = i % 2 == 0;
                await WaitAsync(() => ReadSignal(preview, 1) != 0 && mouse.Checked == enabled,
                    $"第 {i + 1} 次收起设置后，游戏鼠标开关未切换");
                await WaitAsync(() => enabled ? window.MouseRelay?.Ready.IsCompletedSuccessfully == true : window.MouseRelay == null,
                    $"第 {i + 1} 次切换后，游戏鼠标代理状态未同步");
                await WaitAsync(() => PreviewInputFocus.Inside(window, preview));
            }
            if (changes != 5) throw new InvalidOperationException("游戏鼠标快捷键产生了重复操作。");
            await PressModeAsync(window, preview, Keys.W);
            await AcknowledgeAsync(window, "游戏鼠标已暂停");
            await WaitAsync(() => watch.Checked && preview.InputBlocked && shield.Visible && window.MouseRelay == null);
            if (mouse.Enabled || !mouse.Checked || !new PreviewPreferences(path).HideMousePauseReminder)
                throw new InvalidOperationException("观看时未保留暂停前的游戏鼠标选择或提示偏好。");
            await WaitForFramesAsync(preview, 1);
            await SendSampleAsync(window, preview, shield, 1, pointer);
            await AcknowledgeAsync(window, "当前处于观看模式");
            await WaitForFramesAsync(preview, 1);
            var saved = new PreviewPreferences(path);
            if (!saved.HideWatchClickReminder || !saved.WatchMode)
                throw new InvalidOperationException("误触提醒或观看模式未保存。");
            Console.WriteLine("观看模式画面持续刷新，键鼠计数不变，游戏鼠标已暂停，两项提示分别保存。");

            await CheckWatchWindowAsync(window, preview, shield, controls);
            await PressModeAsync(window, shield, Keys.W);
            await WaitAsync(() => !preview.InputBlocked && !shield.Visible && window.MouseRelay?.Ready.IsCompletedSuccessfully == true);
            await PressModeAsync(window, preview, Keys.G);
            await WaitAsync(() => !mouse.Checked && window.MouseRelay == null);
            await SendSampleAsync(window, preview, preview, 1, pointer);
            await WaitForFramesAsync(preview, 2);
            Console.WriteLine("恢复控制后游戏鼠标重新就绪，关闭游戏鼠标后 F8、滚轮、右键和左键各新增一次。");
            await CheckWingShortcutsAsync(window, preview, watch);

            for (int i = 0; i < 5; i++)
            {
                bool enable = i % 2 == 0;
                await PressModeAsync(window, enable ? preview : shield, Keys.W);
                await WaitAsync(() => preview.InputBlocked == enable && watch.Checked == enable && shield.Visible == enable);
            }
            await SendSampleAsync(window, preview, shield, 2, pointer);
            await WaitForFramesAsync(preview, 2);
            if (!window.Enabled || preview.VerifyConnectedChildSession().Id != session)
                throw new InvalidOperationException("连续切换后重复弹窗或连接发生变化。");
            Console.WriteLine("连续切换五次后保持观看，已勾选的误触提示没有重复出现。");
            // 旧窗口尚未销毁时，重复开启也可能成功。断开到重连的整段日志中只能新增一次开启记录。
            int beforeDisconnect = CountWatchStarts(log);
            await DisconnectWatchAsync(preview, window);
            // 与音频重连的首次连接间隔一致，留出旧连接的收尾时间。连接前会再次核验编号和断开状态。
            await Task.Delay(1000);
            if (!window.Enabled || window.OwnedForms.OfType<PaperDialog>().Any(d => d.Visible) ||
                preview.LastInputBlockFailure != null || watch.Checked || shield.Visible || window.RegisteredChildShortcuts.Count != 0)
                throw new InvalidOperationException("断开期间出现意外弹窗、输入错误，或旧连接仍保留观看状态和快捷键。");
            if (CountWatchStarts(log) != beforeDisconnect)
                throw new InvalidOperationException("断开时重复向旧连接施加了观看保护。");
            await ConnectWatchAsync(preview, store, session);
            await WaitAsync(() => preview.InputBlocked && watch.Checked && shield.Visible &&
                window.RegisteredChildShortcuts.Count == 3 && window.Enabled);
            await WaitForFramesAsync(preview, 2);
            await SendSampleAsync(window, preview, shield, 2, pointer);
            await WaitForFramesAsync(preview, 2);
            if (CountWatchStarts(log) != beforeDisconnect + 1)
                throw new InvalidOperationException("重连后观看模式的自动开启次数有误。");
            await PressModeAsync(window, shield, Keys.W);
            await WaitAsync(() => !preview.InputBlocked && PreviewInputFocus.Inside(window, preview));
            if (new PreviewPreferences(path).WatchMode) throw new InvalidOperationException("退出观看后偏好未更新。");
            Console.WriteLine("同一子会话重连后沿用观看模式，退出后控制权已交还。");
        }
        catch
        {
            var state = target.GetSnapshot();
            Console.Error.WriteLine($"色块窗口进程状态={state.State}，退出码={state.ExitCode}。");
            Console.Error.WriteLine($"观看={watch.Checked}，输入阻断={preview.InputBlocked}，接收层={shield.Visible}，主窗可用={window.Enabled}，弹窗数={window.OwnedForms.OfType<PaperDialog>().Count(d => d.Visible)}。");
            Console.Error.WriteLine($"已注册组合={string.Join("、", window.RegisteredChildShortcuts.Select(SettingsHotkey.Describe))}，预览焦点={PreviewInputFocus.Inside(window, preview)}，游戏鼠标={mouse.Checked}。");
            throw;
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await target.TerminateAsync(cleanup.Token);
        }
    }

    /// <summary>从本次验收窗口的活动日志统计实际生效次数，覆盖开关状态未变的重复操作。</summary>
    private static int CountWatchStarts(ActivityLogView log) =>
        log.Lines.Count(line => line.Contains("已开启观看模式", StringComparison.Ordinal));

    /// <summary>小窗靠左给外展页留出空间。收起时同步检查快捷键与指针各自恢复的时刻。</summary>
    private static async Task CheckWingShortcutsAsync(ParchmentPreviewForm window, Control preview, SettingsSwitch watch)
    {
        Rectangle work = Screen.FromControl(window).WorkingArea;
        window.Left = work.Left;
        var placement = SettingsPlacement.Measure(window.Bounds, work, window.DeviceDpi, false, SettingsEntryStyle.Brass);
        if (!placement.Outside)
        {
            Console.WriteLine("当前屏幕放不下外展侧栏，跳过外展焦点检查。");
            return;
        }

        await WaitForFramesAsync(preview, 2);
        await PressModeAsync(window, preview, Keys.S);
        await WaitAsync(() => watch.FindForm() is SettingsWing { Visible: true, ContainsFocus: true });
        var wing = (SettingsWing)watch.FindForm()!;
        await Task.Delay(placement.Duration + 80);
        if (window.HasPreviewFocus() || window.CanCaptureGameMouse())
            throw new InvalidOperationException("外展侧栏仍打开时预览已开始接收操作。");
        wing.Close();
        await WaitAsync(() => PreviewInputFocus.Inside(window, preview));
        if (!window.HasPreviewFocus() || (wing.Visible && window.CanCaptureGameMouse()))
            throw new InvalidOperationException("焦点交回画面时快捷键仍被过滤，或外展页尚未收起就已允许锁定鼠标。");
        Console.WriteLine(wing.Visible ? "外展收起期间，快捷键已恢复，鼠标仍自由。" : "外展侧栏已直接收起，快捷键已恢复。");
        await WaitAsync(() => !wing.Visible && window.CanCaptureGameMouse());
    }

    /// <summary>检查最大化、还原和后台预览切换后，接收层与真实可见画面仍然重合。</summary>
    private static async Task CheckWatchWindowAsync(ParchmentPreviewForm window, Control preview, WatchSurface shield, Control[] controls)
    {
        window.Size = window.MinimumSize;
        foreach (var state in new[] { FormWindowState.Normal, FormWindowState.Maximized, FormWindowState.Normal })
        {
            window.WindowState = state;
            await WaitAsync(() => shield.RectangleToScreen(shield.ClientRectangle) == PreviewMouseCapture.VisibleBounds(preview));
            await WaitForFramesAsync(preview, 1);
            await WaitAsync(() => VisibleCaptionMatches(window), "等待缩放结束，核对观看标题");
            Console.WriteLine($"观看标题核对通过，窗口 {window.Size}。");
        }
        controls.OfType<Button>().Single(b => b.AccessibleName == "最小化").PerformClick();
        await WaitAsync(() => Application.OpenForms.OfType<BackgroundPreviewWindow>().Any());
        await Task.Delay(350);
        Application.OpenForms.OfType<BackgroundPreviewWindow>().Single().ReturnToPreview();
        await WaitAsync(() => PreviewInputFocus.Inside(window, shield));
        await WaitForFramesAsync(preview, 1);
        Console.WriteLine("最大化、还原和后台预览返回后，观看画面与接收层正常。");
    }

    /// <summary>只采样自有标题栏的左侧文字区域，核对实机画面与完整的观看标题一致。</summary>
    private static bool VisibleCaptionMatches(ParchmentPreviewForm window)
    {
        int left = window.Padding.Left + window.LogicalToDeviceUnits(8);
        var area = new Rectangle(left, window.Padding.Left, window.LogicalToDeviceUnits(380),
            window.Padding.Top - window.Padding.Left);
        var origin = window.PointToScreen(area.Location);
        if (GetForegroundWindow() != window.Handle || WindowFromPoint(origin) != window.Handle ||
            WindowFromPoint(new Point(origin.X + area.Width - 1, origin.Y + area.Height - 1)) != window.Handle)
            throw new InvalidOperationException("观看标题栏被遮挡。");
        using Bitmap expected = new(area.Width, area.Height), actual = new(area.Width, area.Height);
        using (var graphics = Graphics.FromImage(expected))
        {
            graphics.Clear(Color.FromArgb(73, 55, 42));
            window.PaintCaption(graphics, new Rectangle(Point.Empty, area.Size), true);
        }
        using (var graphics = Graphics.FromImage(actual))
            graphics.CopyFromScreen(origin, Point.Empty, area.Size);
        // 屏幕和内存位图的字体抗锯齿方式不同。按笔画覆盖范围比较，避免把字形边缘的细微色差当成缺字。
        int different = 0, ink = 0;
        for (int x = window.LogicalToDeviceUnits(28); x < area.Width; x++)
        for (int y = 0; y < area.Height; y++)
        {
            bool text = expected.GetPixel(x, y).G > 126;
            if (text) ink++;
            if (text != (actual.GetPixel(x, y).G > 126)) different++;
        }
        return ink > 0 && different * 6 < ink;
    }

    /// <summary>仅响应验收窗口预期的两种提示，拒绝确认任何其他弹窗。</summary>
    private static async Task AcknowledgeAsync(Form window, string title)
    {
        await WaitAsync(() => window.OwnedForms.OfType<PaperDialog>().Any(d => d.Visible));
        var dialog = window.OwnedForms.OfType<PaperDialog>().Single(d => d.Visible);
        var items = Descendants(dialog).ToArray();
        if (!items.OfType<Label>().Any(c => c.Text == title))
            throw new InvalidOperationException($"未出现预期的「{title}」提示。");
        items.OfType<CheckBox>().Single(c => c.Text == "不再提示").Checked = true;
        items.OfType<Button>().Single(c => c.Text == "知道了").PerformClick();
        await WaitAsync(() => window.Enabled && !dialog.Visible);
    }

    /// <summary>在预览或本机接收层拥有焦点时执行真实组合键。</summary>
    private static async Task PressModeAsync(Form window, Control receiver, Keys key)
    {
        await WaitAsync(() => PreviewInputFocus.Inside(window, receiver));
        await PressShortcutAsync(() => PreviewInputFocus.Inside(window, receiver), Keys.LControlKey, Keys.LMenu, key);
    }

    /// <summary>只有目标测试画面可见且焦点正确才发送一组样本，点击前再次核对鼠标命中窗口。</summary>
    private static async Task SendSampleAsync(Form window, ChildSessionPreviewControl preview, Control receiver, int count,
        TestPointer testPointer)
    {
        preview.VerifyConnectedChildSession();
        var area = PreviewMouseCapture.VisibleBounds(preview);
        var point = new Point(area.Left + area.Width / 2, area.Top + area.Height / 4);
        await WaitAsync(() => PreviewInputFocus.Inside(window, receiver) && ReadSignal(preview, count) != 0);
        testPointer.Move(point);
        if (!PreviewInputFocus.Inside(window, receiver) || ReadSignal(preview, count) == 0)
            throw new InvalidOperationException("移动后验收画面失去焦点或被遮挡。");
        // 首次点击激活 ActiveX。退出观看时先发 F8，单独验证键盘焦点已交还。
        if (count == 0)
        {
            TestPointer.SendMouseSample(receiver, point, 2 | 4);
            await Task.Delay(250);
        }
        await PressShortcutAsync(() => PreviewInputFocus.Inside(window, receiver), Keys.F8);
        TestPointer.SendMouseSample(receiver, point, 0x0800, 120); // 滚动一格
        // 第一次误触会打开模态提示，右键留到勾选「不再提示」的下一轮再测。
        if (receiver == preview || count == 2) TestPointer.SendMouseSample(receiver, point, 8 | 16);
        if (count > 0) TestPointer.SendMouseSample(receiver, point, 2 | 4);
    }

    /// <summary>确认鼠标命中的窗口属于本次验收的原生控件。</summary>
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent, nint child);

    /// <summary>必须先后看到两种不同的中央色块，且两次左右计数均正确，排除静止帧。</summary>
    private static async Task WaitForFramesAsync(Control preview, int count)
    {
        int frames = 0;
        try
        {
            await WaitAsync(() => (frames |= ReadSignal(preview, count)) == 3,
                $"等待子会话动态画面，F8、滚轮、右键和左键各 {count} 次");
        }
        catch (TimeoutException)
        {
            ReadSignal(preview, count, diagnose: true);
            var area = PreviewMouseCapture.VisibleBounds(preview);
            Console.Error.WriteLine($"已见帧标记={frames}，可见范围={area}，宿主激活={preview.FindForm()!.ContainsFocus}。");
            throw;
        }
    }

    /// <summary>只在验收主窗处于前台时采样。</summary>
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    /// <summary>仅读取五个采样点，区分快捷键主键进入了应用和开关没有响应两种情况。画面数据不落盘。</summary>
    private static int ReadSignal(Control preview, int count, bool diagnose = false)
    {
        var owner = preview.FindForm();
        if (owner == null || GetForegroundWindow() != owner.Handle) return 0;
        var area = PreviewMouseCapture.VisibleBounds(preview);
        using var bitmap = new Bitmap(5, 1);
        using var graphics = Graphics.FromImage(bitmap);
        for (int i = 0; i < bitmap.Width; i++)
        {
            Point point = new(area.Left + area.Width * (3 + i) / 10, area.Top + area.Height / 4);
            nint hit = WindowFromPoint(point);
            if (hit != preview.Handle && !IsChild(preview.Handle, hit) &&
                !(Control.FromHandle(hit) is WatchSurface shield && shield.FindForm() == owner))
            {
                if (diagnose) Console.Error.WriteLine($"采样点 {i} 被遮挡。");
                return 0;
            }
            graphics.CopyFromScreen(point, new Point(i, 0), new Size(1, 1));
        }
        Color expected = WatchInputTarget.CountColor(count);
        if (diagnose)
        {
            string[] samples = ["F8", "滚轮", "动态画面", "右键", "左键"];
            for (int i = 0; i < samples.Length; i++)
                if (i != 2 && !Similar(bitmap.GetPixel(i, 0), expected))
                    Console.Error.WriteLine($"{samples[i]} 的计数色块与预期不符或被遮挡。");
        }
        if (!Similar(bitmap.GetPixel(0, 0), expected) || !Similar(bitmap.GetPixel(1, 0), expected) ||
            !Similar(bitmap.GetPixel(3, 0), expected) || !Similar(bitmap.GetPixel(4, 0), expected)) return 0;
        Color pulse = bitmap.GetPixel(2, 0);
        if (Similar(pulse, WatchInputTarget.UnexpectedKey))
            throw new InvalidOperationException("子会话内的测试窗口收到了本应由快捷键处理的主键。");
        return Similar(pulse, WatchInputTarget.First) ? 1 : Similar(pulse, WatchInputTarget.Second) ? 2 : 0;
    }

    /// <summary>逐通道比较，容差小于相邻验收颜色的差值。</summary>
    private static bool Similar(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 32 && Math.Abs(a.G - b.G) <= 32 && Math.Abs(a.B - b.B) <= 32;
}
