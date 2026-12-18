/*
 * 文件职责：在首次登录、连回已断开的子会话、手动断开以及运行期间协调主桌面串流恢复。
 * 调用约定：由持有预览的 UI 线程启动和取消。只有提供方的进程查询和操作在线程池运行。
 * 恢复边界：一次交接最多释放一次串流。用户主动断开、关闭、注销和更新均可取消待执行的重连。
 */
namespace SideStage.App;

/// <summary>每次调用的来源决定是否允许打断现有预览，以及结束后是否需要连回原子会话。</summary>
internal enum RemoteCheck { FirstLogin, BeforeConnect, AfterDisconnect, Monitor, Manual }

/// <summary>按窗口保存提示和恢复进度，避免串流重建引发下一轮自动断开。</summary>
internal sealed class RemoteControlCoordinator(IRemoteControlProvider provider, IRemoteControlHost host,
    Func<int, CancellationToken, Task>? delay = null, IPrimaryDisplay? display = null, Func<long>? clock = null)
{
    private readonly Func<int, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly UuDisplayRecovery _display = new(host, display ?? new WindowsPrimaryDisplay(), clock);
    private CancellationTokenSource? _running;
    private RemoteTarget? _pending;
    private RemoteTarget? _deferred;
    private (RemoteTarget Target, int Service)? _attempted;
    private long _nextCheck;
    private string? _lastWarning;
    internal bool Active { get; private set; }
    internal string? Progress { get; private set; }

    /// <summary>仅在原预览上提供对应的手动恢复入口。</summary>
    internal bool Pending(RemoteTarget target) => _pending == target;

    /// <summary>在原窗口线程响应主屏变化。复查串流与普通轮询共用相同的实例核验和超时。</summary>
    internal Task DisplayChangedAsync() => _display.CheckAsync(InspectAsync, _delay);

    /// <summary>在常规会话轮询里限频检查。后台读取期间允许用户切换设置或直接断开。</summary>
    internal void Observe(RemoteTarget target, bool automatic)
    {
        if (_running != null || Environment.TickCount64 < _nextCheck) return;
        _ = RunAsync(RemoteCheck.Monitor, target, automatic);
    }

    /// <summary>主动操作优先于未完成的后台查询。已进入交接时由用户的断开或关闭操作显式取消。</summary>
    internal async Task RunAsync(RemoteCheck reason, RemoteTarget target, bool automatic = false)
    {
        if (Active || target.Parent == target.Child || target.Parent.Value == 0 || target.Child.Value == 0) return;
        _running?.Cancel();
        using var operation = new CancellationTokenSource();
        _running = operation;
        var token = operation.Token;
        bool reconnect = reason == RemoteCheck.BeforeConnect;
        bool online = reason is RemoteCheck.FirstLogin or RemoteCheck.Monitor or RemoteCheck.Manual;
        if (reason is RemoteCheck.BeforeConnect or RemoteCheck.AfterDisconnect)
            SetProgress("正在检查 UU 远程");
        try
        {
            if (!online && !await WaitForDisconnectAsync(target, token)) return;
            RemoteStream? stream = await InspectAsync(token);
            // 首次登录时旧串流可能尚未退出，给服务留出切换时间。
            if (reason == RemoteCheck.FirstLogin && stream?.Session != target.Child)
            {
                await _delay(1500, token);
                stream = await InspectAsync(token);
            }
            if (stream?.Session != target.Child)
            {
                _pending = null;
                if (stream?.Session == target.Parent)
                {
                    ClearPending();
                    _lastWarning = null;
                }
                return;
            }
            if (reason == RemoteCheck.Monitor && (_attempted == (target, stream.ServiceId) || (_deferred == target && !automatic)))
            {
                _pending = target;
                return;
            }

            // 更新交接时进程会连续变化。只对两次采样一致的实例提示和操作。
            await _delay(750, token);
            if (await InspectAsync(token) != stream) return;
            if (online)
            {
                if (host.ReadLink(target) != RemoteLink.Connected) return;
                _pending = target;
                if (reason == RemoteCheck.Manual || (reason == RemoteCheck.Monitor && !automatic))
                {
                    bool? choice = host.ConfirmRecovery();
                    token.ThrowIfCancellationRequested();
                    if (choice != true)
                    {
                        if (choice == false)
                        {
                            _deferred = target;
                            host.Report("已保留当前连接。稍后可在「高级设置」的「远程连接与主桌面」里恢复 UU 主桌面串流。", LogLevel.Info);
                        }
                        return;
                    }
                    // 用户阅读弹窗期间可能已经重启了 UU 或换了子会话。
                    if (await InspectAsync(token) != stream || host.ReadLink(target) != RemoteLink.Connected) return;
                }
                _display.Capture(target);
                SetProgress("正在恢复主桌面串流");
                _attempted = (target, stream.ServiceId);
                host.Report("UU 串流位于子会话，正在临时断开 RDP，保留子会话。", LogLevel.Info);
                host.Disconnect(target);
                reconnect = true;
                if (!await WaitForDisconnectAsync(target, token)) return;
                await _delay(1000, token);
            }

            token.ThrowIfCancellationRequested();
            if (host.ReadLink(target) != RemoteLink.Disconnected) return;
            if (!online) _display.Capture(target);
            SetProgress("正在恢复主桌面串流");
            _attempted = (target, stream.ServiceId);
            _pending = target;
            await RestoreStreamAsync(target, stream, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                Warn(ex switch
                {
                    OperationCanceledException => "检查 UU 远程超时，已停止本次恢复。",
                    InvalidOperationException => $"UU 远程检查未完成。{ex.Message}",
                    _ => $"无法核实 UU 串流状态，本次已跳过恢复（0x{ex.HResult:X8}）。"
                });
        }
        finally
        {
            // UU 操作失败时也要接回本次主动断开的 RDP。手动断开和取消优先于这次重连。
            if (reconnect && !token.IsCancellationRequested && ReferenceEquals(_running, operation))
                await ResumeAsync(target, token);
            if (ReferenceEquals(_running, operation))
            {
                _running = null;
                _nextCheck = Environment.TickCount64 + 5000;
                Progress = null;
                Active = false;
            }
        }
    }

    /// <summary>分别限制请求退出和等待重建的总时间，避免系统查询缓慢使预览一直停在断开状态。</summary>
    private async Task RestoreStreamAsync(RemoteTarget target, RemoteStream stream, CancellationToken token)
    {
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            limit.CancelAfter(5000);
            await provider.ReleaseAsync(target, stream, limit.Token).WaitAsync(limit.Token);
            limit.Token.ThrowIfCancellationRequested();
        }
        host.Report("已请求结束子会话里的 UU 串流，等待 UU 服务重新选择桌面。", LogLevel.Info);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(10000);
        await WaitForMainDesktopAsync(target, stream, wait.Token);
    }

    /// <summary>等待新实例在主桌面稳定运行。新实例仍在子会话时只提示，留给用户手动重试。</summary>
    private async Task WaitForMainDesktopAsync(RemoteTarget target, RemoteStream previous, CancellationToken token)
    {
        RemoteStream? candidate = null;
        for (int i = 0; i < 20; i++)
        {
            await _delay(500, token);
            if (host.ReadLink(target) != RemoteLink.Disconnected) return;
            var current = await InspectAsync(token);
            if (current != null && current != previous && current == candidate)
            {
                if (current.Session == target.Parent)
                {
                    // 连回子会话时，UU 有可能立即再切过去。等重连后也采到主桌面才解除自动重试限制。
                    _pending = _deferred = null;
                    _lastWarning = null;
                    host.Report("UU 串流已在主桌面重新启动。", LogLevel.Info);
                    // 有的设备在串流启动期间就会改变分辨率，先补查一次，再等待手机重连时的系统通知。
                    _display.Arm(target, current);
                    _ = DisplayChangedAsync();
                }
                else
                {
                    _attempted = (target, current.ServiceId);
                    Warn("UU 串流未回到主桌面，已停止本次自动恢复。");
                }
                return;
            }
            candidate = current;
        }
        Warn("等待 UU 串流恢复超时，请检查 UU 远程是否正常运行。");
    }

    /// <summary>分别确认 ActiveX 和 Windows 的断开状态，原子会话消失时停止等待。</summary>
    private async Task<bool> WaitForDisconnectAsync(RemoteTarget target, CancellationToken token)
    {
        for (int i = 0; i < 50; i++)
        {
            token.ThrowIfCancellationRequested();
            var state = host.ReadLink(target);
            if (state == RemoteLink.Disconnected) return true;
            if (state == RemoteLink.Invalid) break;
            await _delay(200, token);
        }
        Warn("未能确认原子会话已断开，已跳过 UU 串流恢复。");
        return false;
    }

    /// <summary>只对已核验的原目标提交重连，等待登录结果。人工解锁或登录仍使用现有 RDP 界面。</summary>
    private async Task ResumeAsync(RemoteTarget target, CancellationToken token)
    {
        try
        {
            if (host.ReadLink(target) != RemoteLink.Disconnected)
            {
                Warn("原子会话状态发生变化，已取消自动重连。");
                return;
            }
            SetProgress("正在重新连接子会话");
            token.ThrowIfCancellationRequested();
            host.Reconnect(target);
            for (int i = 0; i < 60; i++)
            {
                await _delay(500, token);
                var state = host.ReadLink(target);
                if (state == RemoteLink.Connected)
                {
                    host.Report($"已连回子会话 {target.Child.Value}。", LogLevel.Info);
                    return;
                }
                if (state == RemoteLink.Invalid || (i > 2 && state == RemoteLink.Disconnected)) break;
            }
            Warn("子会话尚未就绪，请检查登录画面或手动连接。");
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) Warn($"未能连回原子会话。{ex.Message}");
        }
    }

    /// <summary>限制单次查询时长。窗口关闭后即使系统查询才返回，也不能继续操作。</summary>
    private async Task<RemoteStream?> InspectAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(4000);
        var stream = await provider.InspectAsync(limit.Token).WaitAsync(limit.Token);
        limit.Token.ThrowIfCancellationRequested();
        return stream;
    }

    /// <summary>窗口开始交接时暂时禁用会发起另一条 RDP 连接的命令。</summary>
    private void SetProgress(string message)
    {
        Progress = message;
        Active = true;
    }

    /// <summary>后台检查可能持续遇到同一错误，活动日志仅记录第一次。</summary>
    private void Warn(string message)
    {
        if (_lastWarning != message) host.Report(message, LogLevel.Warning);
        _lastWarning = message;
    }

    /// <summary>确认串流回到主桌面后，允许下一次独立的串流切换触发提醒。</summary>
    private void ClearPending()
    {
        _pending = _deferred = null;
        _attempted = null;
    }

    /// <summary>用户主动离开、切换设置或取消连接时，让旧操作放弃串流和待执行的重连。</summary>
    internal void Cancel()
    {
        _display.Cancel();
        var running = _running;
        _running = null;
        Active = false;
        Progress = null;
        ClearPending();
        _nextCheck = 0;
        running?.Cancel();
    }
}
