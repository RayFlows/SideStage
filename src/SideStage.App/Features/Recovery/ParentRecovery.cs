/*
 * 文件职责：管理远程断开到主桌面恢复完成的生命周期，包括重复通知、取消与结果回报。
 * 调用约定：在同一界面线程观察和消费目标；由宿主过滤消息来源并传入当前权限判断。
 * 安全边界：不能凭断开消息自行选择目标，也不通过锁屏通知发起恢复。
 */
using SideStage.Core.Sessions;

namespace SideStage.App;

/// <summary>每个预览窗口独立持有一个恢复控制器，不依赖具体窗体或本机配置。</summary>
internal sealed class ParentRecovery(
    Func<SessionId, CancellationToken, Task<(bool InputReady, string Detail)>> recover,
    Action<string, LogLevel> report)
{
    private readonly ParentDisconnectWatch _watch = new();
    private CancellationTokenSource? _pending;

    /// <summary>只记录预览控件核验过的子会话，保留断开前最后一次有效采样。</summary>
    internal void Observe(SessionSnapshot parent, SessionId? verifiedChild) => _watch.Observe(parent, verifiedChild);

    /// <summary>查询失败时撤回尚未消费的绑定，不打断已经开始的输入复检。</summary>
    internal void ClearTarget() => _watch.ClearTarget();

    /// <summary>新连接使上一轮异步结果失效，新的目标必须重新核验。</summary>
    internal void OnRemoteConnect()
    {
        Cancel();
        _watch.OnRemoteConnect();
    }

    /// <summary>主动锁屏立即撤回目标；若系统已断开，则继续等待独立的远程断开消息。</summary>
    internal void OnLock(bool disconnected)
    {
        if (!disconnected) _watch.OnLock();
    }

    /// <summary>解锁后允许下一轮正常采样，但不直接恢复旧绑定。</summary>
    internal void OnUnlock() => _watch.OnUnlock();

    /// <summary>
    /// 无论是否有权限都消费本轮通知，避免重新开启设置后追溯恢复。
    /// 取消或替换后，即便系统操作延迟完成，也不再报告旧连接的结果。
    /// </summary>
    internal async Task OnRemoteDisconnectAsync(bool allowed)
    {
        if (_watch.TakeDisconnect() is not { } child || !allowed) return;
        using var lifetime = new CancellationTokenSource();
        _pending?.Cancel();
        _pending = lifetime;
        try
        {
            var result = await recover(child, lifetime.Token);
            if (!lifetime.IsCancellationRequested)
                report($"子会话 {child.Value}：{result.Detail}", result.InputReady ? LogLevel.Info : LogLevel.Warning);
        }
        catch (Exception ex)
        {
            if (!lifetime.IsCancellationRequested)
                report($"子会话 {child.Value} 未能自动接回主桌面：{ex.Message}", LogLevel.Warning);
        }
        finally { if (ReferenceEquals(_pending, lifetime)) _pending = null; }
    }

    /// <summary>关窗、撤回权限、主动断开或准备更新时，同时清除绑定并取消等待。</summary>
    internal void Cancel()
    {
        _watch.ClearTarget();
        _pending?.Cancel();
    }
}
