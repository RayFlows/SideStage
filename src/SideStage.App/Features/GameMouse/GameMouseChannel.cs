/*
 * 文件职责：组合 Windows 库的子会话鼠标代理与当前桌面的原始鼠标捕获。
 * 边界约定：仅在远端隐藏指针时补发相对移动；菜单中的自由指针仍由 RDP 定位。
 */
using SideStage.Core.Sessions;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

/// <summary>一个连接独占一组输入资源，临时释放光标不终止远端代理。</summary>
internal sealed class GameMouseChannel(SessionId target) : IGameMouseChannel
{
    private readonly PreviewMouseCapture _capture = new();
    internal ChildMouseRelay Relay { get; } = new(target, onlyWhenCursorHidden: true);
    public Task Ready => Relay.Ready;
    public Task Completion => Relay.Completion;

    /// <summary>按 RDP 实际画面映射最近的锁点，不可捕获时清除尚未发送的移动。</summary>
    public void Capture(Form owner, Control preview)
    {
        Point? anchor = Relay.RefreshCursorLock(preview.RectangleToScreen(preview.ClientRectangle));
        if (!_capture.Start(owner, preview, anchor)) Relay.Clear();
    }

    /// <summary>读取一次 WM_INPUT，未注册捕获时由捕获器忽略。</summary>
    public void Read(nint rawInput) => _capture.Read(rawInput, Relay);

    /// <summary>解除本机鼠标限制并清空远端锁点和位移。</summary>
    public void Release()
    {
        _capture.Dispose();
        Relay.Clear();
    }

    /// <summary>即使 Windows 无法恢复原始设备注册也要结束代理连接。</summary>
    public void Dispose()
    {
        try { _capture.Dispose(); }
        finally { Relay.Dispose(); }
    }
}
