/*
 * 文件职责：在真实 Windows 桌面上检查预览窗的焦点切换和圆角合成。
 * 测量方式：对自有窗体切换焦点、改变背板颜色，通过屏幕像素检查实际显示效果。
 * 使用方式：dotnet run --project tests/Sidetto.App.FrameCheck；可附带一个路径输出验收截图，
 *   --horizontal 对比左右拖边和设置抽屉，--horizontal-drag 和 --horizontal-bounds 分别只测抽屉拖边和直接改宽，
 *   --surface 对比上下拖边，--vertical 检查黑块和鼠标命中，
 *   --resize 测量首次显示、拖边及展开侧栏的耗时并检查右缘对齐，--caption-buttons 检查窗口状态切换后的标题键底色。
 */
using System.Diagnostics;
using System.Runtime.InteropServices;
using Sidetto.App;
using Sidetto.Core.Sessions;
using Sidetto.Windows.Platform.Windows;

namespace Sidetto.App.FrameCheck;

internal static class Program
{
    /// <summary>为专门测内侧抽屉的用例模拟靠右停放。三种入口和自动换边另用真实屏幕工作区验收。</summary>
    internal static Rectangle RightEdge(Rectangle bounds)
    {
        var work = Screen.GetWorkingArea(bounds);
        return Rectangle.FromLTRB(work.Left, work.Top, bounds.Right, work.Bottom);
    }

    /// <summary>显示测试背板、焦点目标和实际验收窗体，退出时统一释放。仅在交互式桌面运行。</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // 无控制台的验收进程可能使用系统代码页，重定向时明确与批量脚本约定 UTF-8。
        if (Console.IsOutputRedirected) Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        if (args is ["--startup-uninstall-fixture", var action, var key, ..] && Guid.TryParseExact(key, "D", out var fixtureKey))
            return StartupUninstallFixture.Run(action, fixtureKey);
        // 自动验收必须让窗口回调异常直接导致进程失败，不能由系统的「继续」对话框掩盖。
        bool captionButtons = args is ["--caption-buttons"];
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args is ["--installer-home", var setupId] && Guid.TryParseExact(setupId, "D", out var installerTrial))
            return StartupUninstallFixture.ShowHome(installerTrial);
        if (args is ["--assistant", var assistantImage]) return AssistantCheck.Run(assistantImage);
        if (args is ["--assistant-process", var assistantApp]) return AssistantCheck.CheckLifetime(assistantApp);
        if (args is ["--assistant-transport", var transportApp]) return AssistantCheck.CheckLifetime(transportApp, viaAgent: true);
        if (args is ["--project-notices", var output]) return ProjectNoticeCheck.Run(output);
        if (args is ["--privilege-drawer"]) return SettingsInteractionCheck.CheckPrivilegeAndConnect();
        if (args is ["--uu-settings", var uuImage]) return SettingsInteractionCheck.CheckUuSettings(uuImage);
        if (args is ["--live-uu", var child, var runKey] && uint.TryParse(child, out uint childId) &&
            childId is > 0 and < uint.MaxValue && Guid.TryParseExact(runKey, "N", out var uuRun))
            return UuRecoveryCheck.Run(new SessionId(childId), uuRun);
        if (args is ["--rdp-activity-log"]) return SettingsInteractionCheck.CheckRdpActivityLog();
        if (args is ["--home-session", var homeImage]) return SettingsInteractionCheck.CheckHomeSession(homeImage);
        if (args is ["--reconnect", var reconnectImage]) return AudioReconnectCheck.CheckSurface(reconnectImage);
        if (args is ["--privilege-drawer", var drawerImage]) return SettingsInteractionCheck.CheckPrivilegeAndConnect(drawerImage);
        if (args is ["--info-surface", var infoImage]) return SettingsInteractionCheck.CheckPrivilegeAndConnect(infoImage, infoOnly: true);
        if (args is ["--credential-reminder", var reminderImage]) return SettingsInteractionCheck.CheckCredentialReminder(reminderImage);
        if (args is ["--credential-save", var saveImage]) return SettingsInteractionCheck.CheckCredentialSave(saveImage);
        if (args is ["--paper-dialogs", var confirmImage]) return SettingsInteractionCheck.CheckPaperDialogs(confirmImage);
        if (args is ["--preview-preferences"]) return SettingsInteractionCheck.CheckPreviewPreferences();
        if (args is ["--drawer-memory"]) return SettingsInteractionCheck.CheckDrawerMemory();
        if (args is ["--settings-hotkey"]) return HotkeyInteractionCheck.Run();
        if (args is ["--shortcut-feedback", var feedbackImage]) return ShortcutFeedbackCheck.Run(feedbackImage);
        if (args is ["--live-watch"]) return LiveInputSwitchCheck.RunWatch(null);
        if (args is ["--live-watch", var session] && uint.TryParse(session, out uint expected) && expected is > 0 and < uint.MaxValue)
            return LiveInputSwitchCheck.RunWatch(new SessionId(expected));
        if (args is ["--watch-target", var target] && int.TryParse(target, out int sessionId))
            return WatchInputTarget.Run(sessionId);
        if (args is ["--live-input-switch"]) return LiveInputSwitchCheck.Run();
        if (args is ["--window-mouse-capture"]) return LiveInputSwitchCheck.CheckWindowCapture();
        if (args is ["--mouse-target"]) return MouseTargetCheck.InspectAsync().GetAwaiter().GetResult();
        if (args is ["--mouse-lock"]) return MouseTargetCheck.ReadLiveLockAsync().GetAwaiter().GetResult();
        if (args is ["--check-camera-metric"]) return MouseTargetCheck.CheckMetric();
        if (args is ["--measure-game-turn"]) return MouseTargetCheck.MeasureAsync().GetAwaiter().GetResult();
        if (args is ["--measure-game-turn-admin"]) return MouseTargetCheck.MeasureElevatedAsync().GetAwaiter().GetResult();
        if (args is ["--drive-camera", var run] && Guid.TryParseExact(run, "N", out var runId))
            return MouseTargetCheck.MeasureAsync(runId).GetAwaiter().GetResult();
        if (args is ["--observe-camera", var ticket] && Guid.TryParseExact(ticket, "N", out var cameraId))
            return MouseTargetCheck.ObserveCamera(cameraId);
        if (args is ["--observe-mouse-target", var trial] && Guid.TryParseExact(trial, "N", out var observationId))
            return MouseTargetCheck.Observe(observationId);
        if (args is ["--hotkey-appearance", var hotkeyImage]) return HotkeyInteractionCheck.Run(hotkeyImage);
        if (args is ["--startup-toggle", var fixture] && Guid.TryParseExact(fixture, "N", out var fixtureId))
            return StartupInventoryCheck.CheckToggle(fixtureId);
        if (args is ["--startup-broker"]) return StartupBrokerCheck.RunAsync().GetAwaiter().GetResult();
        if (args is ["--startup-broker-child", var brokerId, var parentId] && Guid.TryParseExact(brokerId, "N", out var id)
            && int.TryParse(parentId, out int parent) && parent > 0)
            return StartupBrokerCheck.ReadDecision(id, parent) == 1 ? 0 : 1;
        if (args.FirstOrDefault() == "--startup-inventory") return StartupInventoryCheck.Run(args.ElementAtOrDefault(1));
        if (args is ["--update-window", var image]) return UpdateWindowCheck.Run(image);
        if (args is ["--preview-update"]) return UpdateWindowCheck.Preview();
        if (args is ["--update-entries", "auto"]) return UpdateEntryTrial.Run(startup: true);
        if (args is ["--update-entries", "manual"]) return UpdateEntryTrial.Run(startup: false);
        if (args is ["--check-update-entries"]) return UpdateEntryTrial.Verify();
        if (args is ["--check-update-entries", "--background"]) return UpdateEntryTrial.Verify(background: true);
        Rectangle work = Screen.PrimaryScreen!.WorkingArea;
        Rectangle initial = new(work.Left + (work.Width - 960) / 2, work.Top + (work.Height - 640) / 2, 960, 640);
        // 背板也覆盖最外一档拖动轨迹以外的采样点，确保读回的黑色确实来自测试窗。
        Rectangle backing = Rectangle.Inflate(initial, 240, 120);
        using Form back = new() { FormBorderStyle = FormBorderStyle.None, TopMost = true,
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = backing, BackColor = Color.Black };
        using Form other = new() { Text = "焦点切换测试", ShowInTaskbar = false, TopMost = true,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(backing.Left, backing.Top, 160, 45) };
        bool liveAdaptive = args is ["--live-adaptive-size"];
        bool liveResize = liveAdaptive || args is ["--live-resize"] or ["--live-drawer-jump"];
        bool liveAudio = args is ["--live-audio"];
        var vault = liveResize || liveAudio ? new WindowsChildSessionCredentialStore() :
            new WindowsChildSessionCredentialStore($"Sidetto.FrameCheck.{Guid.NewGuid():N}");
        string logDirectory = Path.Combine(Path.GetTempPath(), "Sidetto.FrameCheck", Guid.NewGuid().ToString("N"));
        string? openedFolder = null;
        int folderOpenCount = 0;
        // 首次使用场景只改变内存中的开关，配合独立凭据项走正式首页的完整路径。
        bool dpiCycle = args.FirstOrDefault() == "--dpi-cycle";
        bool homeLayout = dpiCycle || args.FirstOrDefault() == "--home-layout";
        bool drawerLayout = args.FirstOrDefault() == "--drawer-layout";
        bool entryStyles = args.FirstOrDefault() == "--settings-entry";
        bool wingResize = args is ["--wing-resize"] or ["--wing-resize", _];
        var firstUse = wingResize || entryStyles || homeLayout || drawerLayout || captionButtons || args is ["--first-use", _] or ["--settings"] or ["--settings", _] ? new FirstUseSessions() : null;
        long buildStart = Stopwatch.GetTimestamp();
        string preferenceKey = $@"Software\Sidetto.FrameCheck\{Guid.NewGuid():N}";
        using ParchmentPreviewForm window = new(vault, logDirectory, folder => { openedFolder = folder; folderOpenCount++; },
            pollSessions: !wingResize && !entryStyles && !homeLayout && !drawerLayout && !captionButtons && args is not ["--connected-resize"], sessionInspector: firstUse,
            enableChildSessions: firstUse is null ? null : firstUse.EnableAsync, settingsKey: preferenceKey,
            credentialCheck: new(_ => Task.CompletedTask)) { StartPosition = FormStartPosition.Manual, TopMost = true,
            Bounds = initial, SettingsWorkArea = entryStyles || wingResize ? Screen.GetWorkingArea : RightEdge };
        window.Disposed += (_, _) => Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(preferenceKey, false);
        TimeSpan buildTime = Stopwatch.GetElapsedTime(buildStart);
        back.Show();
        other.Show(back);
        long showStart = Stopwatch.GetTimestamp();
        window.Show(back);
        if (args is ["--resize"])
        {
            Application.DoEvents();
            Console.WriteLine($"构造窗口 {buildTime.TotalMilliseconds:F0} ms，" +
                $"首次显示及处理绘制 {Stopwatch.GetElapsedTime(showStart).TotalMilliseconds:F0} ms");
        }
        SetForegroundWindow(window.Handle);
        Settle();
        if (wingResize) return SurfaceResizeCheck.RunWing(window, back, args.ElementAtOrDefault(1));
        if (entryStyles)
        {
            back.Bounds = work;
            back.BackColor = Color.FromArgb(226, 230, 231);
            SettingsInteractionCheck.CheckEntries(window, preferenceKey, args.ElementAtOrDefault(1));
            return 0;
        }
        if (captionButtons) return SettingsInteractionCheck.CheckCaptionButtons(window);
        if (dpiCycle)
        {
            HomeDpiCycleCheck.Run(window, args.ElementAtOrDefault(1));
            return 0;
        }
        if (drawerLayout)
        {
            DrawerLayoutCheck.Run(window, args.ElementAtOrDefault(1));
            return 0;
        }
        if (homeLayout)
        {
            HomeLayoutCheck.Run(window, args.ElementAtOrDefault(1));
            return 0;
        }
        if (args is ["--first-use", var screenshot])
        {
            SettingsInteractionCheck.CheckFirstUse(window, firstUse!, screenshot);
            return 0;
        }
        if (liveAudio) return AudioReconnectCheck.Run(window);
        if (liveResize || args is ["--connected-resize"] or ["--drawer-jump"])
        {
            back.Bounds = work;
            back.BackColor = ConnectedResizePixels.Backdrop;
            back.Refresh();
            if (args is ["--drawer-jump"]) return DrawerExpansionCheck.Run(window);
            return ConnectedResizeCheck.Run(window, liveResize, args is ["--live-drawer-jump"], liveAdaptive);
        }
        if (args is ["--settings"] or ["--settings", _])
        {
            try
            {
                // 交互采样需要按钮真正位于屏幕内，小窗滚动另有专门步骤覆盖。
                window.Size = new Size(Math.Min(work.Width, window.LogicalToDeviceUnits(960)),
                    Math.Min(work.Height, window.LogicalToDeviceUnits(640)));
                window.Location = new Point(work.Left + (work.Width - window.Width) / 2, work.Top + (work.Height - window.Height) / 2);
                Settle();
                int result = SettingsInteractionCheck.Run(window, firstUse!, args.ElementAtOrDefault(1));
                if (folderOpenCount != 2 || openedFolder != logDirectory ||
                    !File.ReadAllText(Directory.GetFiles(logDirectory, "*.log").Single()).Contains("测试日志"))
                    throw new InvalidOperationException("气泡链接与本次日志写入目录不符，或日志未写入。");
                return result;
            }
            finally { vault.Delete(); }
        }
        if (args is ["--surface"]) return SurfaceResizeCheck.Run(window);
        if (args is ["--horizontal"]) return SurfaceResizeCheck.Run(window, horizontal: true);
        if (args is ["--horizontal-drag"]) return SurfaceResizeCheck.RunDrawer(window, drag: true) ? 0 : 1;
        if (args is ["--horizontal-bounds"]) return SurfaceResizeCheck.RunDrawer(window, drag: false) ? 0 : 1;
        if (args is ["--vertical"]) return VerticalResizeCheck.Run(window);
        if (args is ["--resize"]) return ResizeCheck.Run(window);
        // 未知选项或被错误拆开的参数不能静默退回默认圆角测试，避免批量验收出现假通过。
        if (args.Length > 1 || args.Length == 1 && args[0].StartsWith('-'))
        {
            Console.Error.WriteLine("无法识别验收场景或参数数量不正确。");
            return 2;
        }
        bool passed = true;
        for (int cycle = 0; cycle < 3; cycle++)
        {
            other.Activate();
            Settle();
            passed &= CheckRim(window, other, "失焦");
            window.Activate();
            Settle();
            passed &= CheckRim(window, window, "复焦");
        }

        window.WindowState = FormWindowState.Maximized;
        Settle(650);
        passed &= CheckRim(window, window, "最大化");
        window.WindowState = FormWindowState.Normal;
        window.Bounds = new Rectangle(initial.X - 12, initial.Y - 8, initial.Width + 24, initial.Height + 16);
        Settle(650);
        passed &= CheckRim(window, window, "还原并移动、缩放");

        // 同一个圆角分别叠在黑、白背板上，只有真正的半透明像素会跟随背板部分变亮。
        using Bitmap dark = Capture(window);
        back.BackColor = Color.White;
        back.Refresh();
        Settle();
        using Bitmap light = Capture(window);
        passed &= CheckCorners(dark, light, window.DeviceDpi);
        if (passed && args.Length == 1) light.Save(args[0], System.Drawing.Imaging.ImageFormat.Png);
        return passed ? 0 : 1;
    }

    /// <summary>向验收窗口提供尚未启用子会话的首次使用状态，只在内存中处理启用请求。</summary>
    internal sealed class FirstUseSessions : ISessionInspector
    {
        private bool _enabled;

        /// <summary>允许验收用例改变下一轮系统查询的结果，包括已有子会话、没有子会话和查询失败。</summary>
        internal Func<SessionSnapshot?> ReadChild { get; set; } = () => null;

        /// <summary>返回固定的已登录主桌面，保证截图和断言不受本机活动会话影响。</summary>
        public SessionSnapshot GetCurrentSession() =>
            new(new SessionId(1), SessionConnectionState.Active, false, DateTimeOffset.UtcNow) { IsLocked = false };

        /// <summary>向正式轮询提供当前用例指定的子会话观测值。</summary>
        public SessionSnapshot? TryGetChildSession() => ReadChild();

        /// <summary>提供用于首页回读的当前开关。</summary>
        public bool IsChildSessionsEnabled() => _enabled;

        /// <summary>只模拟系统接受启用请求。</summary>
        internal Task EnableAsync()
        {
            _enabled = true;
            return Task.CompletedTask;
        }
    }

    /// <summary>在真实消息循环中等待重绘与桌面合成，防止误测窗口动画的中间帧。</summary>
    internal static void Settle(int milliseconds = 200)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(10); }
        DwmFlush();
    }

    /// <summary>截取测试窗客户区在桌面上的合成结果，包含半透明曲线与背板混合后的颜色。</summary>
    private static Bitmap Capture(Form window)
    {
        Point border = window.PointToScreen(new Point(window.ClientSize.Width / 2, 4));
        nint occupant = WindowFromPoint(border);
        if (occupant != window.Handle)
        {
            GetWindowThreadProcessId(occupant, out int process);
            throw new InvalidOperationException($"采样点 {border} 被其他窗口遮挡（进程 {process}），无法测量实际窗框。");
        }
        Bitmap result = new(window.ClientSize.Width, window.ClientSize.Height);
        using Graphics graphics = Graphics.FromImage(result);
        graphics.CopyFromScreen(window.PointToScreen(Point.Empty), Point.Empty, result.Size);
        return result;
    }

    /// <summary>验证前台归属与四边中点处的实际铜色，能识别系统激活描边覆盖客户区的回归。</summary>
    private static bool CheckRim(Form window, Form expectedActive, string stage)
    {
        using Bitmap frame = Capture(window);
        int inset = (int)Math.Round(4 * window.DeviceDpi / 96f);
        int w = frame.Width, h = frame.Height;
        Color[] colors = [frame.GetPixel(w / 2, inset), frame.GetPixel(inset, h / 2),
            frame.GetPixel(w - 1 - inset, h / 2), frame.GetPixel(w / 2, h - 1 - inset)];
        bool ok = Form.ActiveForm == expectedActive &&
            colors.All(c => c.R is >= 95 and <= 180 && c.R - c.B >= 20);
        Console.WriteLine($"{stage} {ok} 焦点匹配={Form.ActiveForm == expectedActive} " +
            $"{string.Join(" ", colors.Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}"))}");
        return ok;
    }

    /// <summary>仅抽取四条理论圆弧边界上的像素，逐角统计黑白背板之间的中间亮度差。</summary>
    private static bool CheckCorners(Bitmap dark, Bitmap light, int dpi)
    {
        double radius = BronzeWindowFrame.CornerRadius * dpi / 96d;
        bool passed = true;
        for (int corner = 0; corner < 4; corner++)
        {
            int mixed = 0;
            for (int y = 0; y < radius; y++)
            {
                double dy = radius - (y + .5);
                int x = (int)Math.Floor(radius - Math.Sqrt(radius * radius - dy * dy));
                int px = (corner & 1) == 0 ? x : dark.Width - x - 1;
                int py = (corner & 2) == 0 ? y : dark.Height - y - 1;
                int delta = light.GetPixel(px, py).R - dark.GetPixel(px, py).R;
                if (delta is > 12 and < 240) mixed++;
            }
            Console.WriteLine($"圆角 {corner} 过渡像素 {mixed}/{radius:F0}");
            passed &= mixed >= radius / 3;
        }
        return passed;
    }

    /// <summary>等待桌面合成器提交上一轮窗口绘制。</summary>
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    /// <summary>检查采样位置是否确由正在验收的窗体占据。</summary>
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    /// <summary>报告占用测试采样点的进程编号，便于区分窗口遮挡和错误的圆角裁切。</summary>
    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(nint window, out int process);

    /// <summary>请求把本进程的验收窗设为前台；系统拒绝时，焦点断言仍会明确报告未通过。</summary>
    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(nint window);
}
