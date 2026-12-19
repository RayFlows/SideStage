/*
 * 文件职责：在独立窗口核对助手首次显示、收进托盘和主窗口退出时的行为，不连接子会话或远控软件。
 */
using System.Diagnostics;
using Sidetto.App;
using Sidetto.Core.Processes;
using Sidetto.Core.Sessions;
using Sidetto.Windows.Processes;

namespace Sidetto.App.FrameCheck;

internal static class AssistantCheck
{
    /// <summary>在模拟状态之间切换，验证状态刷新既不会抢先执行操作，也不会唤起已经收起的助手。</summary>
    internal static int Run(string path)
    {
        var initial = new AssistantStatus("已连接", "串流位于子会话", "暂未检测到远控", false,
            true, false, false, "", "暂无远程连接记录。");
        var active = initial with { Authorized = true, Automatic = true, Activity = "已保留当前连接。" };
        var requests = new List<AssistantAction>();
        using var window = new AssistantWindow(7, requests.Add);
        int shown = 0;
        window.ShownOnDesktop += () => shown++;
        window.Start(initial);
        Application.DoEvents();
        if (!window.Visible || window.ShowInTaskbar || window.ControlBox || window.TopMost ||
            !Screen.PrimaryScreen!.WorkingArea.Contains(window.Bounds)) throw new InvalidOperationException("助手首次显示位置异常。");
        Capture(window, path);
        var minimize = Find<Button>(window).Single(button => button.AccessibleName == "最小化到系统托盘");
        minimize.PerformClick();
        window.UpdateStatus(active);
        Application.DoEvents();
        if (window.Visible || window.IsDisposed || shown != 1) throw new InvalidOperationException("收起后窗口被状态刷新唤起。");
        window.UpdateStatus(active with { Connection = "等待重新连接" });
        window.UpdateStatus(active);
        if (window.Visible || shown != 1) throw new InvalidOperationException("自动重连唤起了已收起的助手。");
        active = active with { OpenRequest = 1 };
        window.UpdateStatus(active);
        window.UpdateStatus(active);
        if (!window.Visible || shown != 2) throw new InvalidOperationException("主动重连后助手没有正常展开一次。");
        window.MinimizeToTray();
        window.OpenFromTray();
        Application.DoEvents();
        if (!window.Visible) throw new InvalidOperationException("托盘还原失败。");
        SettingsInteractionCheck.CheckAssistantCaption(window);
        using (var reminder = new RemoteReminder())
        {
            reminder.Show(window);
            Application.DoEvents();
            if (!window.Enabled || reminder.Modal ||
                Math.Abs(reminder.Left + reminder.Right - window.Left - window.Right) > 4 ||
                Math.Abs(reminder.Top + reminder.Bottom - window.Top - window.Bottom) > 4)
                throw new InvalidOperationException("主桌面提醒阻塞操作或未按窗口居中。");
            Find<CheckBox>(reminder).Single().Checked = true;
            Find<Button>(reminder).Single(b => b.Text == "稍后处理").PerformClick();
            if (!reminder.IsDisposed || !reminder.Suppress || reminder.Restore)
                throw new InvalidOperationException("稍后处理或不再提示未生效。");
        }
        var heading = Find<SettingsCaption>(window).Single(c => c.Text == "自动恢复");
        var pause = Find<PaperComboBox>(window).Single();
        if (!heading.Visible || !pause.Visible || heading.PointToScreen(new(0, heading.Height)).Y > pause.PointToScreen(Point.Empty).Y)
            throw new InvalidOperationException("自动恢复分组的标题和选项顺序错误。");
        Capture(window, Path.ChangeExtension(path, "authorized.png"));
        CheckRecovery(window, active, requests, path);
        window.Close();
        if (window.Visible || window.IsDisposed) throw new InvalidOperationException("用户关闭未收进托盘。");
        window.OpenFromTray();
        if (!window.Visible || window.OwnedForms.Length != 0) throw new InvalidOperationException("托盘还原时出现了恢复确认。");
        window.MinimizeToTray();
        window.ShutDown();
        if (!window.IsDisposed) throw new InvalidOperationException("主程序退出后助手仍然存在。");
        Console.WriteLine("助手窗口首次展开、最小化、后台更新、托盘还原、关闭、操作确认、重连和退出通过。");
        return 0;
    }

    /// <summary>只操作助手自己的弹窗，主程序由内存中的请求列表代替。</summary>
    private static void CheckRecovery(AssistantWindow window, AssistantStatus active, List<AssistantAction> requests, string path)
    {
        var desk = active with { Uu = "暂未检测到串流", CanRestoreUu = false, ToDesk = "已连入子会话", CanRestoreToDesk = true };
        foreach (var state in new[] { active, desk })
        {
            string name = state.CanRestoreUu ? "UU 远程" : "ToDesk";
            string effect = state.CanRestoreUu ? "UU 远程会短暂断开" : "ToDesk 自行切回主桌面";
            foreach (string choice in new[] { "取消", "关闭", "撤销授权", "切换桌面", "立即恢复" })
            {
                window.UpdateStatus(state);
                int before = requests.Count;
                bool prompted = false;
                window.BeginInvoke(() =>
                {
                    var dialog = Application.OpenForms.OfType<PaperDialog>().Single();
                    var text = string.Join(" ", Find<Control>(dialog).Where(item => item is Label or PaperTextView).Select(item => item.Text));
                    if (choice == "取消") Capture(dialog, Path.ChangeExtension(path, state.CanRestoreUu ? "uu.png" : "todesk.png"));
                    if (dialog.Owner != window || !dialog.Modal || dialog.AcceptButton != dialog.CancelButton ||
                        dialog.CancelButton is not Button { Text: "取消" } ||
                        Math.Abs(dialog.Left + dialog.Right - window.Left - window.Right) > 4 ||
                        Math.Abs(dialog.Top + dialog.Bottom - window.Top - window.Bottom) > 4)
                        throw new InvalidOperationException($"{name} 恢复确认未在助手内居中或默认操作异常。");
                    if (!text.Contains($"将 {name} 切回主桌面") || !text.Contains(effect) ||
                        !text.Contains("其他设备可以看到并操作您的主桌面") || !text.Contains("程序会保留") ||
                        !text.Contains("脚本可能暂停") || requests.Count != before)
                        throw new InvalidOperationException($"{name} 恢复前未完整说明影响。实际内容为「{text}」。");
                    prompted = true;
                    if (choice == "撤销授权") window.UpdateStatus(state with { Authorized = false });
                    else if (choice == "切换桌面") window.UpdateStatus(state with { CanRestoreUu = false, CanRestoreToDesk = false });
                    else if (choice == "关闭") dialog.Close();
                    else
                    {
                        if (choice == "立即恢复") window.UpdateStatus(state with { Activity = "更新活动日志。" });
                        Find<Button>(dialog).Single(button => button.Text == choice).PerformClick();
                    }
                    if (dialog.DialogResult == DialogResult.None)
                        throw new InvalidOperationException($"{choice} 后确认窗口仍在等待操作。");
                });
                Find<SettingsActionRow>(window).Single(row => row.Visible).PerformClick();
                if (!prompted || requests.Count != before + (choice == "立即恢复" ? 1 : 0))
                    throw new InvalidOperationException($"{name} 的「{choice}」处理异常。");
            }
        }
        if (requests is not [AssistantAction.RestoreUu, AssistantAction.RestoreToDesk])
            throw new InvalidOperationException("助手提交的远控应用与确认窗口不一致。");
        Console.WriteLine("UU 远程和 ToDesk 恢复确认的归属、居中、说明、取消、状态失效和提交通过。");
    }

    /// <summary>只替换目标桌面，启动、核验和显示回执都走主窗口的实际逻辑。</summary>
    internal static int CheckLifetime(string app, bool viaAgent = false)
    {
        using var self = Process.GetCurrentProcess();
        using var owner = new Control();
        _ = owner.Handle;
        var session = new SessionId((uint)self.SessionId);
        var launcher = new LocalLauncher(Path.GetFullPath(app), session, viaAgent);
        int opened = 0, warnings = 0;
        var link = new AssistantLink((message, level) =>
        {
            Console.WriteLine(message);
            if (level == LogLevel.Warning) warnings++;
            if (message.EndsWith("的助手已展开。", StringComparison.Ordinal)) opened++;
        }, launcher);
        var state = new AssistantStatus("已连接", "未开启", "未开启", false, false, false, false, "", "暂无记录。");
        void WaitForOpen(int count)
        {
            var clock = Stopwatch.StartNew();
            while (opened < count && clock.ElapsedMilliseconds < 25000)
            {
                link.Attach(session, () => state, _ => throw new InvalidOperationException("助手主动发起了操作。"));
                Program.Settle(50);
            }
            if (opened != count || !link.Ready || warnings != (viaAgent ? 1 : 0))
                throw new InvalidOperationException("助手启动次数或显示确认异常。");
        }
        try
        {
            link.RequestOpen();
            WaitForOpen(1);
            state = state with { Connection = "等待重新连接" };
            Program.Settle(1100);
            state = state with { Connection = "已连接" };
            link.RequestOpen();
            WaitForOpen(2);
            if (launcher.Attempts != (viaAgent ? 2 : 1))
                throw new InvalidOperationException("再次展开时重复创建助手进程。");
        }
        finally
        {
            var stop = link.StopAsync();
            var clock = Stopwatch.StartNew();
            while (!stop.IsCompleted && clock.ElapsedMilliseconds < 5000) Program.Settle(50);
            if (!stop.IsCompletedSuccessfully || link.Ready) throw new InvalidOperationException("助手未停止。");
        }
        using var process = launcher.Worker;
        if (process == null || !process.WaitForExit(5000) || process.ExitCode != 0)
            throw new InvalidOperationException("主窗口结束后助手未正常退出。");
        Console.WriteLine($"独立助手进程的首次展开、再次展开和退出通过，使用本机会话代理 {viaAgent}。");
        return 0;
    }

    /// <summary>仅允许当前验收桌面。代理模式先模拟一次超时，再用实际的会话代理启动助手。</summary>
    private sealed class LocalLauncher(string app, SessionId session, bool viaAgent) : IChildSessionProcessLauncher
    {
        internal int Attempts { get; private set; }
        internal Process? Worker { get; private set; }

        public async Task<IManagedChildProcess> StartAsync(SessionId targetSessionId, ChildProcessStartRequest request,
            CancellationToken cancellationToken = default)
        {
            if (targetSessionId != session || request.Arguments is not [AssistantLink.Argument, _, _, _])
                throw new InvalidOperationException("验收只能在当前桌面打开助手。");
            Attempts++;
            if (viaAgent && Attempts == 1) throw new ChildProcessLaunchException("AgentTimeout", "模拟首次握手超时。");
            var start = new ProcessStartInfo(app) { UseShellExecute = false };
            foreach (string item in request.Arguments) start.ArgumentList.Add(item);
            var child = viaAgent
                ? await new WindowsTaskSchedulerChildSessionProcessStarter().StartAsync(session,
                    new ChildProcessStartRequest(app, request.Arguments), cancellationToken)
                : Process.Start(start) ?? throw new InvalidOperationException("未能启动验收助手。");
            Worker = Process.GetProcessById(child.Id);
            _ = Worker.Handle;
            return new WindowsManagedChildProcess(child, session, app);
        }
    }

    /// <summary>只读取验收窗口内部的控件。</summary>
    private static IEnumerable<T> Find<T>(Control root) where T : Control
    {
        if (root is T match) yield return match;
        foreach (Control item in root.Controls)
            foreach (T child in Find<T>(item)) yield return child;
    }

    /// <summary>只绘制助手和所属弹窗，截图尺寸包含弹窗的系统标题栏。</summary>
    private static void Capture(Form window, string path)
    {
        using var image = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
