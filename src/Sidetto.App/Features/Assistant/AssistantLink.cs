/*
 * 文件职责：在已核验的子会话里打开本程序的助手窗口，主窗口退出时一并收回托盘图标。
 * 通信范围：只接收本窗口启动的助手发来的固定选项。会话编号、权限和操作目标均由主窗口决定。
 */
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Sidetto.Core.Processes;
using Sidetto.Core.Sessions;

namespace Sidetto.App;

internal enum AssistantAction : byte { RestoreUu, RestoreToDesk, Pause15, Pause30, Pause60, PauseSession, Resume }

/// <summary>助手只接收当前桌面的状态和操作说明，不传递主程序的配置文件或完整日志。</summary>
internal sealed record AssistantStatus(string Connection, string Uu, string ToDesk, bool Authorized,
    bool CanRestoreUu, bool CanRestoreToDesk, bool Automatic, string Pause, string Activity,
    AssistantAction PauseChoice = AssistantAction.Resume, int OpenRequest = 0);

internal sealed class AssistantLink(Action<string, LogLevel> log, IChildSessionProcessLauncher launcher)
{
    internal const string Argument = "--child-assistant";
    internal const byte Shown = 0xff;
    private const string Prefix = "Sidetto.Assistant.";
    private CancellationTokenSource? _stop;
    private Task _lifetime = Task.CompletedTask;
    private SessionId? _session;
    private bool _openRequested;
    private int _openRequest;
    private long? _retryAt;

    internal bool Ready { get; private set; }

    /// <summary>等用户主动发起的连接完成核验后再展开。自动重连不会产生新的展开请求。</summary>
    internal void RequestOpen() => _openRequested = true;

    /// <summary>同一桌面复用助手。首次启动超时后，在下次核验通过时补试一次。</summary>
    internal void Attach(SessionId child, Func<AssistantStatus> status, Action<AssistantAction> request)
    {
        bool open = _openRequested;
        _openRequested = false;
        if (open) _openRequest++;
        bool retry = _session == child && !open;
        if (_session == child && !_lifetime.IsCompleted) return;
        if (retry && (_retryAt == null || Environment.TickCount64 < _retryAt)) return;
        var previous = StopAsync();
        _session = child;
        _stop = new();
        _lifetime = ServeAsync(previous, child, retry, status, request, _stop);
    }

    /// <summary>关窗直接撤销，更新器可以额外等待助手释放正在使用的程序文件。</summary>
    internal Task StopAsync()
    {
        _stop?.Cancel();
        _stop = null;
        _session = null;
        _retryAt = null;
        Ready = false;
        return _lifetime;
    }

    /// <summary>核对 Windows 返回的进程和管道端点。所有界面状态和请求都在主窗线程上处理。</summary>
    private async Task ServeAsync(Task previousLifetime, SessionId child, bool retry, Func<AssistantStatus> status,
        Action<AssistantAction> request, CancellationTokenSource stop)
    {
        var token = stop.Token;
        bool shown = false;
        try
        {
            // 快速关开时，等旧助手释放子会话内的单实例锁。
            await previousLifetime;
            token.ThrowIfCancellationRequested();
            log($"正在{(retry ? "重新" : "")}启动子会话 {child.Value} 的助手。", LogLevel.Info);
            string id = Guid.NewGuid().ToString("N");
            var launch = new ChildProcessStartRequest(Environment.ProcessPath!,
                [Argument, child.Value.ToString(), Environment.ProcessId.ToString(), id]);
            using var worker = await Task.Run(() => launcher.StartAsync(child, launch, token), token);
            using var pipe = new NamedPipeClientStream(".", Prefix + id, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await pipe.ConnectAsync(timeout.Token);
                var process = worker.GetSnapshot();
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int peer) || peer != process.ProcessId ||
                    process.SessionId != child || process.State != ChildProcessState.Running)
                    throw new IOException("无法确认子会话助手的身份。");

                using var writer = new StreamWriter(pipe, leaveOpen: true);
                AssistantStatus? previous = null;
                byte[] message = new byte[1];
                Task<int>? next = null;
                while (!token.IsCancellationRequested)
                {
                    var current = status() with { OpenRequest = _openRequest };
                    if (previous != current)
                    {
                        await writer.WriteLineAsync(JsonSerializer.Serialize(current).AsMemory(), token);
                        await writer.FlushAsync(token);
                        previous = current;
                    }
                    if (!shown)
                    {
                        await pipe.ReadExactlyAsync(message, timeout.Token);
                        token.ThrowIfCancellationRequested();
                        if (message[0] != Shown) throw new IOException("未收到助手窗口的显示确认。");
                        Ready = shown = true;
                        log($"子会话 {child.Value} 的助手已展开。", LogLevel.Info);
                    }
                    next ??= pipe.ReadAsync(message.AsMemory(), token).AsTask();
                    if (await Task.WhenAny(next, Task.Delay(1000, token)) != next) continue;
                    if (await next == 0) throw new EndOfStreamException("助手连接已结束。");
                    next = null;
                    token.ThrowIfCancellationRequested();
                    if (message[0] == Shown) log($"子会话 {child.Value} 的助手已展开。", LogLevel.Info);
                    else if (Enum.IsDefined((AssistantAction)message[0])) request((AssistantAction)message[0]);
                }
            }
            finally
            {
                if (_stop == stop) Ready = false;
                pipe.Close();
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await worker.WaitForExitAsync(wait.Token); }
                catch (OperationCanceledException) { }
            }
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            bool again = !shown && !retry && ex is OperationCanceledException or IOException
                or ChildProcessLaunchException { Stage: "AgentTimeout" };
            if (again) _retryAt = Environment.TickCount64 + 2000;
            string detail = ex is OperationCanceledException ? "等待助手窗口响应超时。" : ex.Message;
            log($"子会话助手暂不可用。{detail}{(again ? "稍后将重试一次。" : "")}", LogLevel.Warning);
        }
        finally
        {
            if (_stop == stop) _stop = null;
            stop.Dispose();
        }
    }

    /// <summary>助手沿用子会话当前用户的普通权限。主窗还没发来状态前不显示任何窗口。</summary>
    internal static int Run(string[] args)
    {
        using var self = Process.GetCurrentProcess();
        if (args is not [Argument, var session, var owner, var id] ||
            !int.TryParse(session, out int child) || child <= 0 || child != self.SessionId ||
            !int.TryParse(owner, out int parent) || parent <= 0 || !Guid.TryParseExact(id, "N", out _)) return 1;
        try
        {
            using var single = new Mutex(false, @"Local\Sidetto.ChildAssistant", out bool created);
            if (!created) return 0;
            using var pipe = new NamedPipeServerStream(Prefix + id, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            pipe.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int peer) || peer != parent) return 1;
            using var reader = new StreamReader(pipe, leaveOpen: true);
            string? first = reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
            if (first == null || JsonSerializer.Deserialize<AssistantStatus>(first) is not { } initial) return 1;
            ApplicationConfiguration.Initialize();
            using var window = new AssistantWindow(child, action => pipe.WriteByte((byte)action));
            using var context = new ApplicationContext();
            window.FormClosed += (_, _) => context.ExitThread();
            window.ShownOnDesktop += () => pipe.WriteByte(Shown);
            window.Start(initial);
            window.BeginInvoke(() => _ = ReadStatusAsync(reader, window));
            Application.Run(context);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or JsonException) { return 1; }
    }

    /// <summary>管道结束时直接回收助手，包括已经收进托盘的窗口。</summary>
    private static async Task ReadStatusAsync(StreamReader reader, AssistantWindow window)
    {
        try
        {
            while (await reader.ReadLineAsync() is { } text && !window.IsDisposed)
                if (JsonSerializer.Deserialize<AssistantStatus>(text) is { } state) window.UpdateStatus(state);
        }
        catch (Exception ex) when (ex is IOException or JsonException or ObjectDisposedException) { }
        finally { if (!window.IsDisposed) window.ShutDown(); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int process);
}
