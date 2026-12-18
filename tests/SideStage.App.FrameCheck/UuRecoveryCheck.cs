/*
 * 文件职责：在真实窗口里验证连接前恢复 UU 主桌面串流、连接已有子会话和主动断开。
 * 运行条件：手动指定已断开的子会话编号，使用现有管理员权限和已保存的本机凭据。
 * 测试边界：只通过应用自己的开关触发恢复。结束时只断开测试连接，保留原子会话和 UU 服务。
 */
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SideStage.Core.Platform.Windows;
using SideStage.Core.Sessions;
using SideStage.Windows.Platform.Windows;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App.FrameCheck;

/// <summary>独立于普通桌面回归的本机联机验收。</summary>
internal static class UuRecoveryCheck
{
    /// <summary>通过应用的连接和断开按钮完成一轮验收，记录原有子会话及后台服务是否保留。</summary>
    internal static int Run(SessionId expected, Guid run)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "SideStage.FrameCheck", run.ToString("N")));
        string key = $@"Software\SideStage.FrameCheck\{run:N}";
        using var log = new StreamWriter(Path.Combine(folder.FullName, "result.log"), false) { AutoFlush = true };
        try
        {
            if (!StartupElevation.IsAdministrator()) throw new InvalidOperationException("需要以管理员身份启动本次验收。");
            var inspector = new WindowsSessionInspector();
            var parent = inspector.GetCurrentSession();
            var vault = new WindowsChildSessionCredentialStore();
            if (!parent.IsDesktopReady || parent.Id == expected || !vault.HasSavedCredentials())
                throw new InvalidOperationException("主桌面或本机凭据未就绪。");
            VerifyDisconnected(inspector, expected);
            var provider = new UuRemoteProvider();
            var before = Inspect(provider, log);
            if (before.Session != expected && before.Session != parent.Id)
                throw new InvalidOperationException("串流属于其他会话。");
            new RemoteControlPreferences(true, false).Write(key);
            using var client = new System.Net.Http.HttpClient();
            using var window = new ParchmentPreviewForm(vault, folder.FullName, settingsKey: key,
                updateFeed: new ReleaseUpdateFeed(client, "1.0.0", null), askLoginMethod: () => (CredentialChoice.Cancel, false),
                remoteProvider: provider, requestPreviewConnection: _ => throw new InvalidOperationException("验收仅允许连接原子会话。"))
            { ShowInTaskbar = false, SettingsWorkArea = Program.RightEdge };
            // 与正式入口共用 WinForms 消息循环，异步检查恢复后仍由原来的 STA 线程操作 ActiveX。
            int result = 1;
            window.Shown += (_, _) => window.BeginInvoke(() =>
            {
                try { result = CheckWindow(window, inspector, expected, parent, provider, before, log); }
                catch (Exception ex) { log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {ex.GetType().Name} {ex.Message}"); }
                finally { window.Dispose(); }
            });
            Application.Run(window);
            return result;
        }
        catch (Exception ex)
        {
            log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {ex.GetType().Name} {ex.Message}");
            return 1;
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(key, false); }
    }

    /// <summary>从真实主窗口点击连接，复查运行期间的串流和主动断开后的桌面归属。</summary>
    private static int CheckWindow(ParchmentPreviewForm window, WindowsSessionInspector inspector, SessionId expected,
        SessionSnapshot parent, UuRemoteProvider provider, RemoteStream before, TextWriter log)
    {
        var controls = Descendants(window).ToArray();
        var preview = controls.OfType<ChildSessionPreviewControl>().Single();
        var connect = controls.OfType<Button>().Single(b => b.Text == "连接");
        var disconnect = controls.OfType<Button>().Single(b => b.Text == "断开连接");
        var mute = controls.OfType<SettingsSwitch>().Single(b => b.Text == "静音子会话");
        Wait(() => connect.Enabled && window.UuEnabled, 5000);
        VerifyDisconnected(inspector, expected);
        try
        {
            log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 请求连接子会话 {expected}。");
            connect.PerformClick();
            Wait(() => preview.LoginCompleted && preview.Enabled && mute.Enabled &&
                preview.VerifiedConnectionTarget == expected, 40000);
            if (preview.VerifyConnectedChildSession().Id != expected) throw new InvalidOperationException("目标已变化。");
            log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 原子会话已连接。");
            var restored = Inspect(provider, log);
            if (restored.Session != parent.Id || restored.ServiceId != before.ServiceId)
                throw new InvalidOperationException("串流未回到主桌面或后台服务发生变化。");
            // 留出一次运行中检查，确认重新连接没有立即把串流带回子会话。
            long until = Environment.TickCount64 + 6000;
            Wait(() => Environment.TickCount64 >= until, 8000);
            if (Inspect(provider, log) != restored || preview.VerifyConnectedChildSession().Id != expected)
                throw new InvalidOperationException("重连后串流或子会话已变化。");
            if (!disconnect.Visible) SendMessageW(window.Handle, 0x0112, 0x1200, 0);
            Wait(() => disconnect.Visible && disconnect.Enabled, 3000);
            disconnect.PerformClick();
            Wait(() => connect.Enabled && preview.GetConnectionState() == RdpPreviewConnectionState.Disconnected, 15000);
            VerifyDisconnected(inspector, expected);
            if (Inspect(provider, log) != restored) throw new InvalidOperationException("主动断开后串流已变化。");
            log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 验收通过，子会话 {expected} 已断开并保留。");
            return 0;
        }
        finally
        {
            if (preview.GetConnectionState() != RdpPreviewConnectionState.Disconnected)
            {
                preview.DisconnectPreview();
                Wait(() => preview.GetConnectionState() == RdpPreviewConnectionState.Disconnected, 8000);
            }
        }
    }

    /// <summary>任何一步发现目标已变化或已被其他窗口接管，立即结束。</summary>
    private static void VerifyDisconnected(WindowsSessionInspector inspector, SessionId expected)
    {
        if (inspector.TryGetChildSession() is not
            {
                IsChildSession: true, StateQueryError: null,
                ConnectionState: SessionConnectionState.Disconnected
            } child || child.Id != expected)
            throw new InvalidOperationException("指定的子会话未处于断开状态。");
    }

    /// <summary>读取应用提供方确认的实例，记录会话和进程编号供交叉核对。</summary>
    private static RemoteStream Inspect(UuRemoteProvider provider, TextWriter log)
    {
        using var limit = new CancellationTokenSource(6000);
        var stream = provider.InspectAsync(limit.Token).WaitAsync(limit.Token).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("未找到运行中的 UU 串流。");
        log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} 服务 {stream.ServiceId}，串流 {stream.ProcessId}，会话 {stream.Session}。");
        return stream;
    }

    /// <summary>枚举验收窗口内的真实设置和命令。</summary>
    private static IEnumerable<Control> Descendants(Control control) =>
        control.Controls.Cast<Control>().SelectMany(Descendants).Prepend(control);

    /// <summary>通过本次验收窗口的系统菜单展开设置。</summary>
    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint w, nint l);

    /// <summary>在原生连接等待期间持续处理窗口和 RDP 回调。</summary>
    private static void Wait(Func<bool> ready, int timeout)
    {
        long end = Environment.TickCount64 + timeout;
        while (!ready())
        {
            if (Environment.TickCount64 >= end) throw new TimeoutException("等待连接状态超时。");
            Application.DoEvents();
            Thread.Sleep(15);
        }
    }
}
