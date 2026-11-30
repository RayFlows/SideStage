/*
 * 文件职责：在已核验的子会话建立相对鼠标通道。每条通道只投递一次与宿主权限匹配的代理，
 * 将高频移动合并为一个待发位移。停止或断线会取消读写并关闭本次管道。
 */
using System.Buffers.Binary;
using System.Threading.Channels;
using SideStage.Core.Platform.Windows;
using SideStage.Core.Sessions;
using SideStage.Core.Processes;
using SideStage.Windows.Processes;

namespace SideStage.Windows.RemoteDesktop;

/// <summary>为指定的本机活动子会话提供可独立启停的相对鼠标输入流。</summary>
public sealed class ChildMouseRelay : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(1);
    private readonly object _gate = new();
    private int _x, _y;
    private bool _queryLock;
    private long _epoch, _lastSample;
    private SessionCursorLock _cursorLock;
    private long _acceptedMoves, _nativePointerMoves;
    /// <summary>指针可见时交由 RDP 定位的批次数，供连接验收区分菜单和转向。</summary>
    internal long NativePointerMoves => Interlocked.Read(ref _nativePointerMoves);
    /// <summary>子会话确认过的非零位移批次数，用于核对输入链路，不保留移动内容。</summary>
    internal long AcceptedMoves => Interlocked.Read(ref _acceptedMoves);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>代理实际验证其输入桌面、接受首次输入后完成。</summary>
    public Task Ready => _ready.Task;
    /// <summary>通道关闭后完成，运行期间发生的投递错误由此任务报告。</summary>
    public Task Completion { get; }
    private int _disposed;

    /// <summary>异步投递代理，Ready 只在代理确认桌面接收输入后完成。Completion 反映整个通道的生命周期。</summary>
    public ChildMouseRelay(SessionId target) : this(target, false) { }

    /// <summary>窗口内自由移动时可选择只在子会话隐藏系统指针后补发相对移动，以免菜单指针移动两次。</summary>
    public ChildMouseRelay(SessionId target, bool onlyWhenCursorHidden)
    {
        Completion = Task.Run(async () =>
        {
            try
            {
                WindowsChildSessionProcessLauncher.ValidateTargetChildSession(new WindowsSessionInspector(), target);
                await new WindowsTaskSchedulerChildSessionProcessStarter().StreamMouseAsync(target, TransferAsync, _stop.Token, onlyWhenCursorHidden);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { _ready.TrySetCanceled(); }
            catch (Exception ex) { _ready.TrySetException(ex); throw; }
        });
    }

    /// <summary>收集未经缩放的移动量。单次合并的上限防止卡顿恢复时产生大幅跳变。</summary>
    public void Move(int dx, int dy)
    {
        lock (_gate)
        {
            _x = (int)Math.Clamp((long)_x + dx, -32767, 32767);
            _y = (int)Math.Clamp((long)_y + dy, -32767, 32767);
        }
        _wake.Writer.TryWrite(true);
    }

    /// <summary>切出画面或按下 Alt 后丢弃未投递的位移。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _x = _y = 0;
            _queryLock = false;
            _cursorLock = default;
            ++_epoch;
        }
    }

    /// <summary>返回最近一次锁点并请求新快照。即使只按键、手不动，下一次界面刷新也会采样。</summary>
    public Point? RefreshCursorLock(Rectangle previewScreenBounds)
    {
        lock (_gate)
        {
            _queryLock = true;
            _wake.Writer.TryWrite(true);
            return Environment.TickCount64 - _lastSample < 250 ? _cursorLock.MapTo(previewScreenBounds) : null;
        }
    }

    /// <summary>每批位移都等候系统接收回执，长时间没有鼠标活动不会触发握手超时。</summary>
    private async Task TransferAsync(Stream pipe, CancellationToken token)
    {
        _ready.TrySetResult();
        byte[] bytes = new byte[8], ack = new byte[1];
        byte[] query = new byte[8], snapshot = new byte[SessionCursorLock.FrameSize];
        while (await _wake.Reader.WaitToReadAsync(token))
        {
            _wake.Reader.TryRead(out _);
            bool readLock, hasMovement;
            long epoch;
            lock (_gate)
            {
                readLock = _queryLock;
                _queryLock = false;
                epoch = _epoch;
                hasMovement = _x != 0 || _y != 0;
                BinaryPrimitives.WriteInt32LittleEndian(bytes, _x);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), _y);
                _x = _y = 0;
            }
            if (readLock)
            {
                long started = Environment.TickCount64;
                await pipe.WriteAsync(query, token);
                await pipe.ReadExactlyAsync(snapshot, token);
                var state = SessionCursorLock.Read(snapshot);
                lock (_gate)
                {
                    // Alt 或失焦可能发生在管道往返期间，旧采样与旧位移一并作废。
                    if (epoch != _epoch) continue;
                    _cursorLock = state;
                    _lastSample = started;
                }
            }
            if (!hasMovement) continue;
            await pipe.WriteAsync(bytes, token);
            await pipe.ReadExactlyAsync(ack, token);
            if (ack[0] == 3)
            {
                Interlocked.Increment(ref _nativePointerMoves);
                continue;
            }
            if (ack[0] == 2) throw new InvalidOperationException("子会话前台程序以管理员权限运行，请以管理员身份启动 SideStage 后再开启鼠标模式。");
            if (ack[0] != 1) throw new InvalidOperationException("子会话没有接收鼠标位移。");
            Interlocked.Increment(ref _acceptedMoves);
        }
    }

    /// <summary>取消正在握手或传输的专用通道。等待后台读写退出后再回收取消源。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        _wake.Writer.TryComplete();
        _ = Completion.ContinueWith(t => { _ = t.Exception; _stop.Dispose(); }, TaskScheduler.Default);
    }
}
