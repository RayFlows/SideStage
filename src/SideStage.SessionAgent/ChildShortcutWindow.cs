/*
 * 文件职责：在已核验的子会话注册 Windows 快捷键，并把命中通知送回预览窗口。
 * 组合约定：1 表示打开高级设置，2 表示切换观看/控制模式；宿主据此区分入口。
 * 生命周期：窗口只接收系统消息。宿主断开管道时，消息循环退出并归还快捷键。
 */
using System.Runtime.InteropServices;
using SideStage.Core.Processes;
using SideStage.Input;

namespace SideStage.SessionAgent;

internal sealed class ChildShortcutWindow(Stream pipe) : NativeWindow
{
    private const byte SettingsSignal = 1;
    private const byte ToggleWatchModeSignal = 2;

    private readonly SettingsHotkey _settingsHotkey = new();
    private readonly SettingsHotkey _toggleHotkey = SettingsHotkey.ForWatchMode();
    private System.Windows.Forms.Timer? _releaseTimer;
    private Keys _settingsChord;
    private Keys _toggleChord;
    private Keys _pendingChord;
    private byte _pendingSignal;

    /// <summary>在同一线程创建消息窗口、注册组合并处理消息，确保热键的归属与释放顺序一致。</summary>
    internal void Listen(SessionAgentLaunchRequest request, CancellationToken handshake)
    {
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        using var stopped = new CancellationTokenSource();
        using var releaseTimer = new System.Windows.Forms.Timer { Interval = 15 };
        _releaseTimer = releaseTimer;
        _settingsChord = (Keys)request.Shortcut;
        _toggleChord = (Keys)request.Shortcut2;
        releaseTimer.Tick += NotifyWhenReleased;
        try
        {
            if (_settingsChord != Keys.None && !_settingsHotkey.TryBind(Handle, _settingsChord))
                throw new InvalidOperationException("子会话内打开设置的快捷键已被占用，请更换组合。");
            if (_toggleChord != Keys.None && !_toggleHotkey.TryBind(Handle, _toggleChord))
                throw new InvalidOperationException("子会话内切换观看模式的快捷键已被占用，请更换组合。");
            SessionAgentProtocol.WriteFrameAsync(pipe, new SessionAgentLaunchResponse(
                true, 0, request.ExpectedSessionId, null, null, null), handshake).GetAwaiter().GetResult();
            _ = WaitForHostExitAsync(Handle, stopped.Token);
            Application.Run();
        }
        finally
        {
            stopped.Cancel();
            _settingsHotkey.Release();
            _toggleHotkey.Release();
            DestroyHandle();
        }
    }

    /// <summary>宿主无需发送键值。收到结束字节或管道关闭时唤醒消息线程退出。</summary>
    private async Task WaitForHostExitAsync(nint window, CancellationToken stop)
    {
        try { await pipe.ReadAsync(new byte[1], stop).ConfigureAwait(false); }
        catch (IOException) { /* 宿主已关闭。 */ }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        if (!stop.IsCancellationRequested) PostMessageW(window, 0x0010, 0, 0);
    }

    /// <summary>只转发我们的 WM_HOTKEY 通知。宿主消失时退出当前的消息循环。</summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            if (_settingsHotkey.Matches(m.WParam))
            {
                Schedule(SettingsSignal, _settingsChord);
                return;
            }

            if (_toggleHotkey.Matches(m.WParam))
            {
                Schedule(ToggleWatchModeSignal, _toggleChord);
                return;
            }
        }

        if (m.Msg == 0x0010) { Application.ExitThread(); return; }
        base.WndProc(ref m);
    }

    /// <summary>记录本次命中的组合与通知字节，等它抬起后再发送。</summary>
    private void Schedule(byte signal, Keys chord)
    {
        _pendingSignal = signal;
        _pendingChord = chord;
        _releaseTimer?.Start();
    }

    /// <summary>等组合键在子会话内抬起后才让侧栏接走焦点，否则下一次返回游戏时可能残留按下的修饰键。</summary>
    private void NotifyWhenReleased(object? sender, EventArgs args)
    {
        if (_pendingSignal == 0 || _pendingChord == Keys.None)
        {
            _releaseTimer?.Stop();
            return;
        }

        if (GetAsyncKeyState(_pendingChord & Keys.KeyCode) < 0 ||
            (_pendingChord.HasFlag(Keys.Control) && GetAsyncKeyState(Keys.ControlKey) < 0) ||
            (_pendingChord.HasFlag(Keys.Alt) && GetAsyncKeyState(Keys.Menu) < 0) ||
            (_pendingChord.HasFlag(Keys.Shift) && GetAsyncKeyState(Keys.ShiftKey) < 0)) return;
        _releaseTimer?.Stop();
        byte signal = _pendingSignal;
        _pendingSignal = 0;
        try { pipe.WriteByte(signal); }
        catch (IOException) { Application.ExitThread(); }
    }

    /// <summary>仅检查注册组合是否已松开。</summary>
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(Keys key);

    /// <summary>把关闭消息交给拥有热键的线程。</summary>
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}
