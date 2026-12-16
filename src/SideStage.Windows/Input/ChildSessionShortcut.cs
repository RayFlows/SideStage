/*
 * 文件职责：在已连接的本机子会话收取指定系统热键的通知。
 * 不读取普通键盘输入。代理有独立生命周期，取消订阅会关闭管道并归还子会话内的热键。
 */
using SideStage.Core.Sessions;
using SideStage.Core.Platform.Windows;
using SideStage.Windows.Processes;

namespace SideStage.Windows.RemoteDesktop;

/// <summary>让宿主能响应已被 RDP 送入子会话的快捷键。</summary>
public static class ChildSessionShortcut
{
    /// <summary>核验目标后在后台建立订阅。注册成功时调用 ready，每次触发调用 pressed，均在后台线程上执行。</summary>
    public static Task ListenAsync(SessionId target, Keys shortcut, Action pressed, Action ready, CancellationToken token) =>
        ListenManyAsync(target, [shortcut], _ => pressed(), _ => ready(), token);

    /// <summary>一次订阅一到三个不同的组合。就绪回调列出实际注册成功的组合，按键回调只通知其中的一项。</summary>
    public static Task ListenManyAsync(SessionId target, IReadOnlyList<Keys> shortcuts, Action<Keys> pressed,
        Action<IReadOnlyList<Keys>> ready, CancellationToken token)
    {
        if (shortcuts.Count is < 1 or > 3 || shortcuts.Contains(Keys.None) ||
            shortcuts.Distinct().Count() != shortcuts.Count)
            throw new ArgumentException("请提供一至三个互不重复的组合键。", nameof(shortcuts));
        Keys[] snapshot = shortcuts.ToArray();
        return Task.Run(async () =>
        {
            WindowsChildSessionProcessLauncher.ValidateTargetChildSession(new WindowsSessionInspector(), target);
            await new WindowsTaskSchedulerChildSessionProcessStarter().ListenShortcutAsync(target, snapshot, pressed, ready, token);
        }, token);
    }
}
