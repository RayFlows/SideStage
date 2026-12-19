/*
 * 文件职责：解释 Windows 会话快照，供环境检查、活动日志和会话操作共用。
 * 操作边界：展示只使用传入的快照；关窗核验按需请宿主读取主会话，不直接操作 Windows。
 */
using Sidetto.Core.Sessions;

namespace Sidetto.App;

/// <summary>解释主桌面及子会话状态，校验当前连接绑定与系统快照是否一致。</summary>
internal static class SessionStatus
{
    /// <summary>首页只看当前主桌面下是否还留有子会话。Windows 已返回编号时，详情暂不可读也保留入口。</summary>
    internal static SessionId? ExistingChildId(SessionSnapshot? child, SessionId parent) =>
        child is { IsChildSession: true, Id.Value: > 0,
            ConnectionState: not (SessionConnectionState.Listen or SessionConnectionState.Reset or SessionConnectionState.Down) }
        && child.Id != parent ? child.Id : null;

    /// <summary>将 Windows 返回的会话编号和状态呈现在纸页上。已取得编号但详情读取失败时保留错误码。</summary>
    internal static string Describe(SessionSnapshot session)
    {
        if (session.StateQueryError is int error)
            return $"会话 {session.Id.Value} · 状态待确认（{error}）";
        string state = session.ConnectionState switch
        {
            SessionConnectionState.Active => session.IsLocked switch { true => "已锁定", false => "活动中", null => "活动中（锁定状态未知）" },
            SessionConnectionState.Connected => "已连接",
            SessionConnectionState.Disconnected => "已断开",
            SessionConnectionState.Init or SessionConnectionState.ConnectQuery => "正在准备",
            SessionConnectionState.Idle => "空闲",
            SessionConnectionState.Shadow => "远程控制中",
            SessionConnectionState.Listen => "正在侦听",
            SessionConnectionState.Reset => "正在重置",
            SessionConnectionState.Down => "不可用",
            _ => "状态待确认",
        };
        return $"会话 {session.Id.Value} · {state}";
    }

    /// <summary>生成一次轮询的日志摘要。只有摘要发生变化时，调用方才需要追加记录。</summary>
    internal static string Summary(bool enabled, SessionSnapshot parent, SessionSnapshot? child) =>
        $"Windows 子会话功能{(enabled ? "已启用" : "未启用")}，主桌面为{Describe(parent)}，" +
        (child is null ? "当前无子会话。" : $"子桌面为{Describe(child)}。");

    /// <summary>先核对连接绑定，再取得主桌面编号。无有效子会话时不额外请求系统查询。</summary>
    internal static bool MatchesChild(SessionSnapshot? child, SessionId bound, Func<SessionSnapshot> readParent) =>
        child is { IsChildSession: true, StateQueryError: null } && child.Id == bound && child.Id != readParent().Id;
}
