/*
 * 文件职责：记录一次远程连接期间可用于恢复的子会话，隔离锁屏和重复断开通知。
 * 使用边界：仅处理已核验的快照，不订阅系统消息或执行实际的桌面切换。
 */
using SideStage.Core.Sessions;

namespace SideStage.App;

/// <summary>只消费前一次已核验的远程连接，防止消息重放、主动锁屏或重新打开开关导致追溯恢复。</summary>
internal sealed class ParentDisconnectWatch
{
    private SessionId? _child;
    private bool _locked, _consumed;

    /// <summary>仅在主桌面仍然活动时更新记录，保留断开通知抵达前最后一次核验的目标。</summary>
    internal void Observe(SessionSnapshot parent, SessionId? verifiedChild)
    {
        if (parent.ConnectionState != SessionConnectionState.Disconnected)
            _child = !_consumed && !_locked && parent.IsDesktopReady ? verifiedChild : null;
    }

    /// <summary>取出并消费目标；同一轮的后续重复通知一律返回空。</summary>
    internal SessionId? TakeDisconnect()
    {
        var target = _child;
        _consumed = true;
        _child = null;
        return target;
    }

    /// <summary>清除原有子会话绑定，下次活动状态采样后才能取得新的绑定。</summary>
    internal void ClearTarget() => _child = null;
    /// <summary>锁屏立即丢弃目标，等待用户解锁。</summary>
    internal void OnLock() { _locked = true; ClearTarget(); }
    /// <summary>解锁本身不授予恢复资格，仍需重新核验子会话。</summary>
    internal void OnUnlock() => _locked = false;
    /// <summary>新的远程连接开始新的通知周期。</summary>
    internal void OnRemoteConnect() { _consumed = false; _locked = false; ClearTarget(); }
}
