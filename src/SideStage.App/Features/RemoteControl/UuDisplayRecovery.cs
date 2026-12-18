/*
 * 文件职责：记录 UU 切回主桌面之前的主屏模式，处理手机稍后重新连入时发生的分辨率变化。
 * 生效范围：仅跟踪本次恢复得到的串流和原来的主屏。两分钟内最多还原一次，取消恢复时一并撤销。
 * 调用约定：由主窗口线程转交显示变化通知。屏幕检查失败不影响子会话重连。
 */
namespace SideStage.App;

/// <summary>一次恢复的主屏记录。切换期间和恢复后的显示变化都按这份记录核对。</summary>
internal sealed class UuDisplayRecovery(IRemoteControlHost host, IPrimaryDisplay display, Func<long>? clock)
{
    private sealed record Snapshot(RemoteTarget Target, Size Child, PrimaryDisplayMode Original);
    private sealed record Watch(Snapshot Before, RemoteStream Stream, long Until);
    private readonly Func<long> _now = clock ?? (() => Environment.TickCount64);
    private Snapshot? _before;
    private Watch? _watch;
    private Watch? _checking;

    /// <summary>用户确认后、交出串流前才读取一次主屏。两个桌面分辨率相同就无需跟踪。</summary>
    internal void Capture(RemoteTarget target)
    {
        Cancel();
        try
        {
            var mode = display.Read(target.Parent);
            var child = host.ChildResolution;
            if (mode == null || mode.Pixels == child) return;
            _before = new(target, child, mode);
            host.Report($"恢复 UU 前，主屏为 {mode.Pixels.Width} × {mode.Pixels.Height}，子会话为 {child.Width} × {child.Height}。", LogLevel.Info);
        }
        catch (Exception ex)
        {
            host.Report($"未能读取主屏分辨率，本次仅恢复 UU 串流（0x{ex.HResult:X8}）。", LogLevel.Warning);
        }
    }

    /// <summary>UU 在主桌面稳定运行后才开始计时，等待手机重新连接。普通连接和失败的恢复没有还原权限。</summary>
    internal void Arm(RemoteTarget target, RemoteStream stream)
    {
        if (_before is { } before && before.Target == target && stream.Session == target.Parent)
            _watch = new(before, stream, _now() + 120_000);
        _before = null;
    }

    /// <summary>合并同一轮显示通知，等驱动完成模式切换后，再核对屏幕、父子会话和 UU 实例。</summary>
    internal async Task CheckAsync(Func<CancellationToken, Task<RemoteStream?>> inspect,
        Func<int, CancellationToken, Task> delay)
    {
        if (_watch is not { } watch || ReferenceEquals(_checking, watch) || !IsCurrent(watch)) return;
        _checking = watch;
        try
        {
            await delay(750, CancellationToken.None);
            if (!IsCurrent(watch)) return;
            var (target, child, original) = watch.Before;
            var current = display.Read(target.Parent);
            if (current == original) return;

            // 换屏、旋转、改成其他分辨率或单独调整刷新率时，保留用户的新选择。
            if (current == null || !original.SameScreen(current) || current.Pixels != child)
            {
                Cancel();
                if (current != null)
                    host.Report($"UU 恢复后主屏已变化，保留当前的 {current.Pixels.Width} × {current.Pixels.Height}。", LogLevel.Info);
                return;
            }

            // 串流可能比 RDP 登录更早就绪。此时等待原会话状态稳定，超时就保留当前显示设置。
            for (int i = 0; i < 12 && host.ReadLink(target) == RemoteLink.Changing; i++)
            {
                await delay(250, CancellationToken.None);
                if (!IsCurrent(watch)) return;
            }
            var link = host.ReadLink(target);
            if (link is not (RemoteLink.Connected or RemoteLink.Disconnected))
            {
                Cancel();
                return;
            }
            var stream = await inspect(CancellationToken.None);
            if (!IsCurrent(watch)) return;
            if (stream == watch.Stream && host.ChildResolution == child &&
                host.ReadLink(target) == link && display.Read(target.Parent) == current)
            {
                string size = $"{original.Pixels.Width} × {original.Pixels.Height}";
                // 切换显示模式可能同步发回新的通知，_checking 会挡住这次重入。
                if (display.Restore(target.Parent, current, original) && display.Read(target.Parent) == original)
                    host.Report($"UU 恢复后主屏变为 {child.Width} × {child.Height}，已还原至 {size}。", LogLevel.Info);
                else
                    host.Report($"未能确认主屏已还原至 {size}，请检查 Windows 显示设置。", LogLevel.Warning);
            }
            if (ReferenceEquals(_watch, watch)) Cancel();
        }
        catch (Exception ex)
        {
            if (!IsCurrent(watch)) return;
            Cancel();
            host.Report($"未能核实 UU 恢复后的主屏设置（0x{ex.HResult:X8}）。", LogLevel.Warning);
        }
        finally
        {
            if (ReferenceEquals(_checking, watch)) _checking = null;
        }
    }

    /// <summary>异步等待期间如果换了一次连接，即便两次会话编号相同也放弃旧结果。</summary>
    private bool IsCurrent(Watch watch)
    {
        if (!ReferenceEquals(_watch, watch)) return false;
        if (_now() < watch.Until) return true;
        Cancel();
        return false;
    }

    /// <summary>撤销未完成的快照和待处理通知，后续变化不再沿用旧分辨率。</summary>
    internal void Cancel()
    {
        _before = null;
        _watch = null;
    }
}
