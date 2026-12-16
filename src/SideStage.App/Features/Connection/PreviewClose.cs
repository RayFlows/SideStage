/*
 * 文件职责：在普通关窗时确认注销意图，防止确认期间目标变化导致误注销。
 * 操作边界：由宿主提供现场状态、确认方式和注销动作；更新退出不经过此流程。
 */
using SideStage.Core.Sessions;

namespace SideStage.App;

/// <summary>决定关闭预览时是否允许注销当前目标。</summary>
internal static class PreviewClose
{
    /// <summary>在确认前后比对同一份意图。无法确定目标时只允许用户明确选择关闭预览。</summary>
    internal static bool Confirm(Func<(bool Active, SessionId? Target)> read,
        Func<SessionId?, bool> ask, Action<SessionId> logoff)
    {
        var before = read();
        if (!before.Active) return true;
        if (!ask(before.Target)) return false;
        if (before.Target is not { } id) return true;
        if (read() != before) throw new InvalidOperationException("连接状态或目标子会话已经变化，请重新关闭窗口并确认。");
        logoff(id);
        return true;
    }
}
