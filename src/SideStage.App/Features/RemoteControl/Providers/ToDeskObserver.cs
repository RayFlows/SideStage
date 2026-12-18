/*
 * 文件职责：观察 ToDesk 服务为一次远控新建的进程，排除常驻窗口和其他用户自行打开的客户端。
 * 适用范围：本机实测的 ToDesk 个人版 5.5.0.0。只读取进程信息，不修改 ToDesk 或结束它的进程。
 */
using System.Diagnostics;
using System.Management;
using SideStage.Core.Sessions;

namespace SideStage.App;

internal sealed class ToDeskObserver : IRemoteStreamObserver
{
    private readonly SemaphoreSlim _queries = new(1, 1);
    private RemoteStream? _verified;

    /// <summary>单独限制后台查询数量，窗口取消操作后仍要等本次 WMI 查询退出。</summary>
    public async Task<RemoteStream?> InspectAsync(CancellationToken token)
    {
        await _queries.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => ReadStream(token), token).ConfigureAwait(false); }
        finally { _queries.Release(); }
    }

    /// <summary>只有服务和常驻窗口时无需查询 WMI。远控建立后核对服务、映像、父进程和创建时间。</summary>
    private RemoteStream? ReadStream(CancellationToken token)
    {
        var processes = Process.GetProcessesByName("ToDesk");
        try
        {
            if (processes.Length < 3) return null;
            token.ThrowIfCancellationRequested();
            using var service = new ManagementObject("Win32_Service.Name='ToDesk_Service'");
            service.Get();
            if ((string)service["State"] != "Running") return null;
            int serviceId = checked((int)(uint)service["ProcessId"]);
            var host = processes.SingleOrDefault(p => p.Id == serviceId && p.SessionId == 0);
            if (host == null) return null;
            string? path = host.MainModule?.FileName;
            if (path == null || !string.Equals(Path.GetFileName(path), "ToDesk.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("无法核实 ToDesk 服务路径。");

            // 本机常驻窗口同样由服务启动，只比对父进程会把它当成一次远控。查询结果不包含命令行。
            using var search = new ManagementObjectSearcher(
                $"SELECT ProcessId FROM Win32_Process WHERE Name='ToDesk.exe' AND ParentProcessId={serviceId} " +
                "AND SessionId<>0 AND CommandLine IS NOT NULL AND NOT (CommandLine LIKE '%--show%')");
            using var results = search.Get();
            RemoteStream? found = null;
            foreach (ManagementObject result in results)
            using (result)
            {
                token.ThrowIfCancellationRequested();
                var worker = processes.SingleOrDefault(p => p.Id == (uint)result["ProcessId"]);
                if (worker == null) return null;
                if (found != null) throw new InvalidOperationException("检测到多个 ToDesk 远控进程，本次保留当前连接。");
                if (worker.StartTime < host.StartTime || !string.Equals(path, worker.MainModule?.FileName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("无法核实 ToDesk 远控进程。");
                found = new(serviceId, worker.Id, worker.StartTime.ToFileTimeUtc(), new SessionId((uint)worker.SessionId));
            }
            if (found == null || found == _verified) return found;
            if (!RemotePublisher.IsTrusted(path, RemotePublisher.ToDesk))
                throw new InvalidOperationException("无法核实 ToDesk 的数字签名。");
            return _verified = found;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }
}
