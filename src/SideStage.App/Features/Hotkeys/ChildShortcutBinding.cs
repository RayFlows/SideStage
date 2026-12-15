/*
 * 文件职责：管理子会话内一个快捷键的订阅、切换和释放，不负责窗口焦点判断或本机热键注册。
 * 线程约定：宿主在界面线程同步订阅，代理通知切回同一消息循环后再次核对订阅身份。
 * 失败处理：保留失败的绑定，避免焦点轮询不断重试；换键或重新连接时允许重试。
 */
using SideStage.Core.Sessions;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

/// <summary>一条订阅只能属于一个已核验的会话和一组按键。</summary>
internal sealed class ChildShortcutBinding
{
    private readonly Func<SessionId, Keys, Action, Action, CancellationToken, Task> _listen;
    private (SessionId, Keys)? _binding;
    private CancellationTokenSource? _stop;

    internal Keys Registered { get; private set; }
    internal string? Error { get; private set; }
    internal event Action? Pressed;
    internal event Action? ErrorChanged;

    /// <summary>默认使用库提供的快捷键代理，验收可替换为受控的通知源。</summary>
    internal ChildShortcutBinding(Func<SessionId, Keys, Action, Action, CancellationToken, Task>? listen = null)
    {
        _listen = listen ?? ChildSessionShortcut.ListenAsync;
    }

    /// <summary>目标、按键未变化时不重复注册。没有已核验目标或组合已禁用时立即撤销。</summary>
    internal void Sync(SessionId? target, Keys keys)
    {
        if (target is not { } session || keys == Keys.None)
        {
            Stop();
            return;
        }
        if (_binding == (session, keys)) return;
        Stop();
        _binding = (session, keys);
        _ = ListenAsync(session, keys);
    }

    /// <summary>对每次实际注册分配独立的取消范围，防止旧消息在相同组合重新注册后生效。</summary>
    private async Task ListenAsync(SessionId target, Keys keys)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        try
        {
            var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("没有可用的窗口消息循环。");
            await _listen(target, keys,
                () => ui.Post(_ => { if (_stop == stop) Pressed?.Invoke(); }, null),
                () => ui.Post(_ => { if (_stop == stop) Registered = keys; }, null), stop.Token);
        }
        catch (Exception ex)
        {
            if (_stop != stop) return;
            Registered = Keys.None;
            Error = $"远程画面内的快捷键不可用。{ex.Message}";
            ErrorChanged?.Invoke();
        }
        finally { if (_stop == stop) _stop = null; }
    }

    /// <summary>先撤销已排队通知的资格，再请求代理取消，最后清除上次失败提示。</summary>
    internal void Stop()
    {
        _binding = null;
        Registered = Keys.None;
        var stop = _stop;
        _stop = null;
        stop?.Cancel();
        if (Error == null) return;
        Error = null;
        ErrorChanged?.Invoke();
    }
}
