/*
 * 文件职责：在已核验的子会话注册最多三组快捷键，一条管道只回传命中的序号。
 * 兼容约定：按请求顺序给每个组合分配独立的消息编号，某个键冲突时其余组合照常使用。
 * 生命周期：窗口只接收系统消息。宿主断开管道时，消息循环退出并归还快捷键。
 */
using System.Runtime.InteropServices;
using SideStage.Core.Processes;
using SideStage.Input;

namespace SideStage.SessionAgent;

internal sealed class ChildShortcutWindow(Stream pipe) : NativeWindow
{
    private readonly List<SettingsHotkey> _hotkeys = [];
    private readonly Queue<int> _pending = new();
    private System.Windows.Forms.Timer? _releaseTimer;
    private int[] _chords = [];

    /// <summary>在同一线程创建消息窗口、注册组合并处理消息，确保热键的归属与释放顺序一致。</summary>
    internal void Listen(SessionAgentLaunchRequest request, CancellationToken handshake)
    {
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        using var stopped = new CancellationTokenSource();
        using var releaseTimer = new System.Windows.Forms.Timer { Interval = 15 };
        _releaseTimer = releaseTimer;
        _chords = request.Shortcuts!;
        releaseTimer.Tick += NotifyWhenReleased;
        try
        {
            int registered = 0;
            for (int i = 0; i < _chords.Length; i++)
            {
                var hotkey = new SettingsHotkey(i);
                _hotkeys.Add(hotkey);
                if (hotkey.TryBind(Handle, (Keys)_chords[i])) registered |= 1 << i;
            }
            if (registered == 0) throw new InvalidOperationException("子会话内的快捷键已被占用，请更换组合。");
            SessionAgentProtocol.WriteFrameAsync(pipe, new SessionAgentLaunchResponse(
                true, 0, request.ExpectedSessionId, null, null, null, RegisteredShortcuts: registered),
                handshake).GetAwaiter().GetResult();
            _ = WaitForHostExitAsync(Handle, stopped.Token);
            Application.Run();
        }
        finally
        {
            stopped.Cancel();
            foreach (var hotkey in _hotkeys) hotkey.Release();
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
            for (int i = 0; i < _hotkeys.Count; i++)
            {
                if (!_hotkeys[i].Matches(m.WParam)) continue;
                _pending.Enqueue(i);
                _releaseTimer?.Start();
                return;
            }
        }
        if (m.Msg == 0x0010) { Application.ExitThread(); return; }
        base.WndProc(ref m);
    }

    /// <summary>等组合键在子会话内抬起后才让侧栏接走焦点，否则下一次返回游戏时可能残留按下的修饰键。</summary>
    private void NotifyWhenReleased(object? sender, EventArgs args)
    {
        while (_pending.TryPeek(out int index))
        {
            Keys chord = (Keys)_chords[index];
            if (GetAsyncKeyState(chord & Keys.KeyCode) < 0 ||
                (chord.HasFlag(Keys.Control) && GetAsyncKeyState(Keys.ControlKey) < 0) ||
                (chord.HasFlag(Keys.Alt) && GetAsyncKeyState(Keys.Menu) < 0) ||
                (chord.HasFlag(Keys.Shift) && GetAsyncKeyState(Keys.ShiftKey) < 0)) return;
            _pending.Dequeue();
            try { pipe.WriteByte((byte)(index + 1)); }
            catch (IOException) { Application.ExitThread(); return; }
        }
        _releaseTimer?.Stop();
    }

    /// <summary>仅检查注册组合是否已松开。</summary>
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(Keys key);

    /// <summary>把关闭消息交给拥有热键的线程。</summary>
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}
