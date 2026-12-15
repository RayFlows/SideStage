/*
 * 文件职责：管理单个已核验子会话的鼠标代理，协调异步握手、临时释放与停止。
 * 生命周期：代理就绪后才能捕获；换目标、断开或关闭开关先使旧回调失效，再释放代理。
 * 调用约定：所有入口由同一界面线程调用，控件勾选和日志展示由宿主处理。
 */
using SideStage.Core.Sessions;

namespace SideStage.App;

/// <summary>把代理握手与本机输入资源放在同一个可替换、可释放的生命周期内。</summary>
internal interface IGameMouseChannel : IDisposable
{
    Task Ready { get; }
    Task Completion { get; }

    /// <summary>按当前可见画面同步指针限制。</summary>
    void Capture(Form owner, Control preview);

    /// <summary>转发宿主收到的一条原始鼠标消息。</summary>
    void Read(nint rawInput);

    /// <summary>归还光标并丢弃待发送的位移，不断开代理。</summary>
    void Release();
}

/// <summary>维护一个预览实例的输入状态，避免操作已经失效的会话。</summary>
internal sealed class GameMouseController
{
    private readonly Func<SessionId, IGameMouseChannel> _open;
    private SessionId? _target;
    private bool _ready;
    internal IGameMouseChannel? Channel { get; private set; }
    internal event Action? Started;
    internal event Action<Exception>? Failed;

    /// <summary>正常运行使用 Windows 鼠标通道，测试可独立控制握手和结束时机。</summary>
    internal GameMouseController(Func<SessionId, IGameMouseChannel>? open = null)
    {
        _open = open ?? (target => new GameMouseChannel(target));
    }

    /// <summary>未请求或未核验时停止。新的目标即使未经过完整的断开轮询，也不能复用旧通道。</summary>
    internal void Sync(SessionId? target)
    {
        if (_target == target) return;
        Stop();
        if (target is not { } session) return;
        try
        {
            Channel = _open(session);
            _target = session;
            _ = ObserveAsync(Channel);
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>等待握手与终止两次通知，已替换通道的成功或失败均不改变当前开关。</summary>
    private async Task ObserveAsync(IGameMouseChannel channel)
    {
        try
        {
            await channel.Ready;
            if (Channel != channel) return;
            _ready = true;
            Started?.Invoke();
            await channel.Completion;
        }
        catch (Exception ex)
        {
            if (Channel == channel) Fail(ex);
        }
        finally { if (Channel == channel) Stop(); }
    }

    /// <summary>仅在前台画面内接管光标。按住 Alt、切出或打开侧栏时保留代理但归还指针。</summary>
    internal void SyncCapture(Form owner, Control preview, bool focused)
    {
        if (!_ready || Channel == null) return;
        try
        {
            if (focused && !PreviewMouseCapture.AltDown) Channel.Capture(owner, preview);
            else Channel.Release();
        }
        catch (System.ComponentModel.Win32Exception ex) { Fail(ex); }
    }

    /// <summary>在消息到达时再次检查 Alt，避免两次轮询之间的移动进入子会话。</summary>
    internal void Read(nint rawInput)
    {
        if (_ready && !PreviewMouseCapture.AltDown) Channel?.Read(rawInput);
    }

    /// <summary>先恢复普通输入，再通知界面撤销开关并展示原因。</summary>
    private void Fail(Exception error)
    {
        Stop();
        Failed?.Invoke(error);
    }

    /// <summary>在取消代理之前清空引用，确保同步返回的旧回调不会再次操作窗口。</summary>
    internal void Stop()
    {
        _target = null;
        _ready = false;
        var channel = Channel;
        Channel = null;
        channel?.Dispose();
    }
}
