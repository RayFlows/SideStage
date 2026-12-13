/*
 * 文件职责：在已连接的本机子会话收取指定系统热键的通知。
 * 不读取普通键盘输入。代理有独立生命周期，取消订阅会关闭管道并归还子会话内的热键。
 * 同一个订阅同时承载「打开高级设置」与「切换观看模式」两个组合；触发时回传命中的组合。
 */
using SideStage.Core.Sessions;
using SideStage.Core.Platform.Windows;
using SideStage.Windows.Processes;

namespace SideStage.Windows.RemoteDesktop;

/// <summary>让宿主能响应已被 RDP 送入子会话的快捷键。</summary>
public static class ChildSessionShortcut
{
    /// <summary>核验目标后在后台建立订阅。注册成功时调用 ready，每次触发按命中的组合调用 pressed，均在后台线程上执行。</summary>
    public static Task ListenAsync(
        SessionId target,
        Keys settingsShortcut,
        Keys toggleShortcut,
        Action<Keys> pressed,
        Action ready,
        CancellationToken token) =>
        Task.Run(async () =>
        {
            WindowsChildSessionProcessLauncher.ValidateTargetChildSession(new WindowsSessionInspector(), target);
            await new WindowsTaskSchedulerChildSessionProcessStarter()
                .ListenShortcutAsync(target, settingsShortcut, toggleShortcut, pressed, ready, token);
        }, token);
}
