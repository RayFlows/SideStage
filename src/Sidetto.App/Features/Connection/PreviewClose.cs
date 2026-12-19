/*
 * 文件职责：在普通关窗时确认注销意图，防止确认期间目标变化导致误注销。
 * 操作边界：由宿主提供现场状态、确认方式和注销动作；更新退出不经过此流程。
 */
using Sidetto.Core.Sessions;

namespace Sidetto.App;

/// <summary>决定关闭预览时是否允许注销当前目标。</summary>
internal static class PreviewClose
{
    /// <summary>首页只提醒保留的子会话。已连接的窗口在确认注销前后还需核对同一个目标。</summary>
    internal static bool Confirm(Func<(bool Active, SessionId? Target)> read,
        Func<SessionId?, bool> ask, Action<SessionId> logoff, Func<SessionId, bool> askKeep)
    {
        var before = read();
        if (!before.Active) return before.Target is not { } background || askKeep(background);
        if (!ask(before.Target)) return false;
        if (before.Target is not { } id) return true;
        if (read() != before) throw new InvalidOperationException("连接状态或目标子会话已经变化，请重新关闭窗口并确认。");
        logoff(id);
        return true;
    }
}
