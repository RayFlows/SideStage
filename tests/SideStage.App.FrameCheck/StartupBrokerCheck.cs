/*
 * 文件职责：用主桌面及既有子会话的普通账户客户端，验收启动代理的跨权限判定。
 * 测试使用独立的随机管道名，只读取一字节结果，不修改用户的启动项或连接状态。
 */
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using SideStage.Core.Platform.Windows;
using SideStage.Core.Processes;
using SideStage.StartupGate;
using SideStage.Windows.Processes;

namespace SideStage.App.FrameCheck;

internal static class StartupBrokerCheck
{
    /// <summary>通过真实 WTS 和管道判断主桌面放行、子会话跳过两个结果。可由管理员窗口运行。</summary>
    internal static async Task<int> RunAsync()
    {
        Guid id = Guid.NewGuid();
        using var host = Process.GetCurrentProcess();
        int parent = host.SessionId;
        var child = new WindowsSessionInspector().TryGetChildSession();
        if (child?.IsDesktopReady != true) throw new InvalidOperationException("需要已登录的活动子会话。");
        using var broker = new StartupSessionBroker(DirectoryName(id));
        if (StartupUserAccess.AsUser(() => ReadDecision(id, parent)) != 0) return 3;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var request = new ChildProcessStartRequest(Environment.ProcessPath!,
            ["--startup-broker-child", id.ToString("N"), parent.ToString()]);
        // 仅让检测客户端的启动器沿用普通身份，父桌面的判定通道仍由原来的主窗口令牌提供。
        using var probe = await StartupUserAccess.AsUser(() =>
            new WindowsChildSessionProcessLauncher().StartAsync(child.Id, request, timeout.Token));
        var result = await probe.WaitForExitAsync(timeout.Token);
        if (result.ExitCode != 0) return 4;
        Console.WriteLine($"主窗口管理员={StartupElevation.IsAdministrator()}，普通客户端主桌面放行，子会话跳过。");
        return 0;
    }

    /// <summary>采用与登录代理相同的访问方向和身份级别连接父窗口，核对客户端确实以普通权限运行。</summary>
    internal static int ReadDecision(Guid id, int parent)
    {
        if (StartupElevation.IsAdministrator()) throw new InvalidOperationException("验收客户端必须以普通权限运行。");
        string name = Dispatcher.PipeName(DirectoryName(id)) + "." + parent;
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        pipe.Connect(1000);
        return pipe.ReadByte();
    }

    /// <summary>只使用路径生成隔离名称，两边均不在磁盘上创建测试登记。</summary>
    private static string DirectoryName(Guid id) => Path.Combine(StartupRegistrations.DefaultGateDirectory, id.ToString("N"));
}
