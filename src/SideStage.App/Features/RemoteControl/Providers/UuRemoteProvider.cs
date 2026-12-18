/*
 * 文件职责：从本机已注册的 UU 服务定位它直接启动的串流进程，核对刷新的会话归属。
 * 操作范围：仅在目标子会话已经断开时结束一个已核验的串流实例。由 UU 服务自行重建串流。
 * 权限范围：使用当前窗口已有的权限。服务、客户端、安装文件和 Windows 会话均保持原状。
 */
using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SideStage.Core.Platform.Windows;
using SideStage.Core.Sessions;

namespace SideStage.App;

/// <summary>支持服务目录下 bin\GameViewerServer.exe 这一种已经核实的 UU 安装结构。</summary>
internal sealed class UuRemoteProvider : IRemoteControlProvider
{
    private const string Server = "GameViewerServer";
    private const string Service = "GameViewerService";
    private const uint QueryLimited = 0x1000;
    private const uint Terminate = 1;
    private readonly SemaphoreSlim _queries = new(1, 1);
    private RemoteStream? _verified;

    /// <summary>在后台检查串流。没有运行 UU 的电脑只进行一次按名称的进程枚举。</summary>
    public async Task<RemoteStream?> InspectAsync(CancellationToken token)
    {
        // 系统的同步查询可能晚于窗口超时才返回。避免在后台堆积等待 WMI 的线程。
        await _queries.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => ReadStream(token, refresh: false), token).ConfigureAwait(false); }
        finally { _queries.Release(); }
    }

    /// <summary>固定目标句柄，重新读取独立的服务和会话快照。编号被复用时创建时间仍须一致。</summary>
    public Task ReleaseAsync(RemoteTarget target, RemoteStream stream, CancellationToken token) =>
        Task.Run(() =>
        {
            if (!StartupElevation.IsAdministrator() || stream.Session != target.Child || target.Child == target.Parent)
                throw new InvalidOperationException("无法确认 UU 串流目标或管理员权限。");
            using var process = OpenProcess(QueryLimited | Terminate, false, stream.ProcessId);
            if (process.IsInvalid || !GetProcessTimes(process, out long created, out _, out _, out _))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (created != stream.Created || ReadStream(token, refresh: true) != stream)
                throw new InvalidOperationException("UU 串流实例已变化，本次保留现有串流。");

            // 窗口等待期间，其他 RDP 客户端可能已经接回了这个桌面。
            var sessions = new WindowsSessionInspector();
            var parent = sessions.GetCurrentSession();
            var child = sessions.TryGetChildSession();
            if (parent.Id != target.Parent || !parent.IsDesktopReady || parent.StateQueryError.HasValue ||
                child is not { IsChildSession: true, StateQueryError: null, ConnectionState: SessionConnectionState.Disconnected }
                || child.Id != target.Child)
                throw new InvalidOperationException("子会话已变化或重新连接，已取消本次串流恢复。");
            token.ThrowIfCancellationRequested();
            if (!TerminateProcess(process, 1)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        }, token);

    /// <summary>从 Windows 查询服务编号、父子关系和两个实际路径。升级交接期间存在多个实例时跳过。</summary>
    private RemoteStream? ReadStream(CancellationToken token, bool refresh)
    {
        var servers = Process.GetProcessesByName(Server);
        try
        {
            if (servers.Length == 0) return null;
            if (servers.Length != 1) throw new InvalidOperationException("检测到多个 UU 串流进程，暂时保留现状。");
            var server = servers[0];
            using var handle = OpenProcess(QueryLimited, false, server.Id);
            if (handle.IsInvalid || !GetProcessTimes(handle, out long created, out _, out _, out _))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            token.ThrowIfCancellationRequested();
            // 同一个进程不会跨会话移动。平时只核对进程编号和创建时间，执行恢复前强制完整复查。
            if (!refresh && _verified is { } last && server.Id == last.ProcessId && created == last.Created)
                return last;
            using var service = new ManagementObject($"Win32_Service.Name='{Service}'");
            service.Get();
            if ((string)service["State"] != "Running") return null;
            int serviceId = checked((int)(uint)service["ProcessId"]);
            using var host = OpenProcess(QueryLimited, false, serviceId);
            if (host.IsInvalid || !GetProcessTimes(host, out long started, out _, out _, out _))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            using var stream = new ManagementObject($"Win32_Process.Handle='{server.Id}'");
            stream.Get();
            token.ThrowIfCancellationRequested();
            if (started > created || !ProcessIdToSessionId(serviceId, out uint serviceSession) || serviceSession != 0 ||
                (uint)stream["ParentProcessId"] != serviceId || !MatchesInstallation(ImagePath(host), ImagePath(handle)))
                throw new InvalidOperationException("无法确认 UU 服务和串流进程的归属，本次保留现有串流。");
            token.ThrowIfCancellationRequested();
            var result = new RemoteStream(serviceId, server.Id, created, new SessionId((uint)stream["SessionId"]));
            if (!refresh) _verified = result;
            return result;
        }
        finally { foreach (var process in servers) process.Dispose(); }
    }

    /// <summary>按服务的真实安装目录推导串流位置，兼容自定义路径，未知布局交给用户确认。</summary>
    internal static bool MatchesInstallation(string? host, string? server)
    {
        if (host == null || server == null || !Path.IsPathFullyQualified(host) ||
            !string.Equals(Path.GetFileName(host), Service + ".exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.Combine(Path.GetDirectoryName(host)!, "bin", Server + ".exe"), server,
                StringComparison.OrdinalIgnoreCase)) return false;
        return File.Exists(host) && File.Exists(server) &&
               FileVersionInfo.GetVersionInfo(host).CompanyName == "NetEase" &&
               FileVersionInfo.GetVersionInfo(server).CompanyName == "NetEase" &&
               RemotePublisher.IsTrusted(host, RemotePublisher.Uu) && RemotePublisher.IsTrusted(server, RemotePublisher.Uu);
    }

    /// <summary>从已核验创建时间的句柄取实际路径，避免依赖 WMI 在当前权限下可能省略的路径字段。</summary>
    private static string ImagePath(SafeProcessHandle handle)
    {
        int length = 32768;
        var image = new StringBuilder(length);
        if (!QueryFullProcessImageName(handle, 0, image, ref length))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return image.ToString();
    }

    /// <summary>查询服务进程所属的 Windows 会话。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ProcessIdToSessionId(int processId, out uint session);

    /// <summary>读取指定进程映像的完整 Win32 路径。</summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder path, ref int size);

    /// <summary>枚举时只申请查询权限，执行恢复时才增加单个进程的终止权限。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    /// <summary>读取进程创建时间的原始 FILETIME，避免时区和字符串转换带来的精度损失。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited,
        out long kernel, out long user);

    /// <summary>向已核验的进程句柄发出退出请求，实际恢复结果由后续观察确认。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);
}
