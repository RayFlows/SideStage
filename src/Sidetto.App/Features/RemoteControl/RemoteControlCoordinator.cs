/*
 * 文件职责：在首次登录、连回已断开的子会话、手动断开以及运行期间协调主桌面串流恢复。
 * 调用约定：由持有预览的 UI 线程启动和取消。只有提供方的进程查询和操作在线程池运行。
 * 恢复边界：一次交接最多释放一次串流。用户主动断开、关闭、注销和更新均可取消待执行的重连。
 */
namespace Sidetto.App;

/// <summary>每次调用的来源决定是否允许打断现有预览，以及结束后是否需要连回原子会话。</summary>
internal enum RemoteCheck { FirstLogin, BeforeConnect, AfterDisconnect, Monitor, Manual, ToDesk, AssistantUu, AssistantToDesk, ConfirmedUu }

/// <summary>按窗口保存提示和恢复进度，避免串流重建引发下一轮自动断开。</summary>
internal sealed class RemoteControlCoordinator(IRemoteControlProvider provider, IRemoteControlHost host,
    Func<int, CancellationToken, Task>? delay = null, IPrimaryDisplay? display = null, Func<long>? clock = null,
    IRemoteStreamObserver? toDesk = null)
{
    private readonly Func<int, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly UuDisplayRecovery _display = new(host, display ?? new WindowsPrimaryDisplay(), clock);
    private readonly IRemoteStreamObserver _toDesk = toDesk ?? new ToDeskObserver();
    private long _nextToDeskCheck;
    private RemoteStream? _lastToDeskAttempt;
    private bool _waitingForToDeskEnd;
    private string? _toDeskWarning;
    private CancellationTokenSource? _running;
    private RemoteTarget? _pending;
    private RemoteTarget? _deferred;
    private (RemoteTarget Target, int Service)? _attempted;
    private long _nextCheck;
    private string? _lastWarning;
    private RemoteStream? _keepUu, _keepToDesk;
    private bool _sampleUu, _sampleToDesk;
    internal RemoteStream? UuStream { get; private set; }
    internal RemoteStream? ToDeskStream { get; private set; }
    internal AssistantPause Pause { get; } = new();
    internal bool AssistantRequest { get; private set; }
    internal bool CheckingFirstLogin { get; private set; }
    internal bool Active => Progress.HasValue;
    internal bool CheckingToDesk { get; private set; }
    internal PreviewProgress? Progress { get; private set; }

    /// <summary>仅在原预览上提供对应的手动恢复入口。</summary>
    internal bool Pending(RemoteTarget target) => _pending == target;

    /// <summary>暂停时保留连接，时限结束后的第一轮只记录当时仍在使用的远控。</summary>
    internal void ChangePause(AssistantAction choice)
    {
        if (Active) return;
        Pause.Set(choice, Environment.TickCount64);
        _running?.Cancel();
        _keepUu = _keepToDesk = null;
        _sampleUu = _sampleToDesk = false;
        _nextCheck = _nextToDeskCheck = 0;
    }

    /// <summary>主窗口取消助手授权时，撤回尚未开始交接的请求。</summary>
    internal void RevokeAssistant()
    {
        if (AssistantRequest && !Active) _running?.Cancel();
    }

    /// <summary>到期时只恢复之后新建的远控，避免刚好打断正在操作的桌面。</summary>
    internal void RefreshPause(long now)
    {
        if (Pause.Expire(now)) _sampleUu = _sampleToDesk = true;
    }

    /// <summary>在原窗口线程响应主屏变化。复查串流与普通轮询共用相同的实例核验和超时。</summary>
    internal Task DisplayChangedAsync() => _display.CheckAsync(InspectAsync, _delay);

    /// <summary>在常规会话轮询里限频检查。后台读取期间允许用户切换设置或直接断开。</summary>
    internal void Observe(RemoteTarget target, bool automatic, bool observeOnly = false)
    {
        if (_running != null || Environment.TickCount64 < _nextCheck) return;
        _ = RunAsync(RemoteCheck.Monitor, target, automatic, observeOnly);
    }

    /// <summary>两款远控共用一次预览交接，各自计时。没有手机连接时只做低频检查。</summary>
    internal void ObserveToDesk(RemoteTarget target, bool observeOnly = false)
    {
        if (_running != null || Environment.TickCount64 < _nextToDeskCheck) return;
        _ = RunAsync(RemoteCheck.ToDesk, target, observeOnly: observeOnly);
    }

    /// <summary>关闭 ToDesk 时仅取消尚未断开预览的检查，保留 UU 已经安排的提示和显示保护。</summary>
    internal void CancelToDeskCheck()
    {
        if (CheckingToDesk && !Active) _running?.Cancel();
        _nextToDeskCheck = 0;
    }

    /// <summary>主动操作优先于未完成的后台查询。已进入交接时由用户的断开或关闭操作显式取消。</summary>
    internal async Task RunAsync(RemoteCheck reason, RemoteTarget target, bool automatic = false, bool observeOnly = false)
    {
        if (Active || target.Parent == target.Child || target.Parent.Value == 0 || target.Child.Value == 0) return;
        bool isToDesk = reason is RemoteCheck.ToDesk or RemoteCheck.AssistantToDesk;
        if (reason == RemoteCheck.ToDesk && _running != null) return;
        _running?.Cancel();
        using var operation = new CancellationTokenSource();
        _running = operation;
        CheckingToDesk = isToDesk;
        AssistantRequest = reason is RemoteCheck.AssistantUu or RemoteCheck.AssistantToDesk;
        var token = operation.Token;
        bool reconnect = reason == RemoteCheck.BeforeConnect;
        bool uuConfirmed = false;
        CheckingFirstLogin = reason == RemoteCheck.FirstLogin;
        bool online = reason is RemoteCheck.FirstLogin or RemoteCheck.Monitor or RemoteCheck.Manual
            or RemoteCheck.AssistantUu or RemoteCheck.ConfirmedUu;
        var expected = reason is RemoteCheck.ConfirmedUu or RemoteCheck.AssistantUu ? UuStream : null;
        if (reason is RemoteCheck.BeforeConnect or RemoteCheck.AfterDisconnect)
            Progress = new("正在检查 UU 远程");
        try
        {
            if (isToDesk)
            {
                await RestoreToDeskAsync(target, token, observeOnly, reason == RemoteCheck.AssistantToDesk);
                return;
            }
            if (!online && !await WaitForDisconnectAsync(target, token)) return;
            RemoteStream? stream = await InspectAsync(token);
            // 首次登录时旧串流可能尚未退出，给服务留出切换时间。
            if (reason == RemoteCheck.FirstLogin && stream?.Session != target.Child)
            {
                await _delay(1500, token);
                stream = await InspectAsync(token);
            }
            token.ThrowIfCancellationRequested();
            UuStream = stream;
            if (observeOnly) return;
            if (expected != null && expected != stream) return;
            if (reason == RemoteCheck.Monitor)
            {
                if (_sampleUu) { _keepUu = stream; _sampleUu = false; }
                if (_keepUu != stream) _keepUu = null;
                if (stream?.Session == target.Child && (Pause.Paused || stream == _keepUu))
                {
                    _pending = target;
                    return;
                }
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
                    bool? choice = host.ConfirmRecovery(reason == RemoteCheck.Manual);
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
                Progress = PreviewProgress.PrepareRemote("UU 远程");
                _attempted = (target, stream.ServiceId);
                host.Report("UU 串流位于子会话，正在临时断开 RDP，保留子会话。", LogLevel.Info);
                host.Disconnect(target);
                reconnect = true;
                if (!await WaitForDisconnectAsync(target, token)) return;
                token.ThrowIfCancellationRequested();
                Progress = PreviewProgress.RestoreUu;
                await _delay(1000, token);
            }

            token.ThrowIfCancellationRequested();
            if (host.ReadLink(target) != RemoteLink.Disconnected) return;
            if (!online)
            {
                _display.Capture(target);
                Progress = new("正在将 UU 远程切回主桌面");
            }
            _attempted = (target, stream.ServiceId);
            _pending = target;
            uuConfirmed = await RestoreStreamAsync(target, stream, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (isToDesk && !token.IsCancellationRequested)
            {
                string message = ex switch
                {
                    OperationCanceledException => "检查 ToDesk 超时。",
                    InvalidOperationException => $"检查 ToDesk 未完成。{ex.Message}",
                    _ => $"无法核实 ToDesk 远控状态（0x{ex.HResult:X8}）。"
                };
                if (_toDeskWarning != message) host.Report(message, LogLevel.Warning);
                _toDeskWarning = message;
            }
            else if (!token.IsCancellationRequested)
                Warn(ex switch
                {
                    OperationCanceledException => "检查 UU 远程超时，已停止本次恢复。",
                    InvalidOperationException => $"UU 远程检查未完成。{ex.Message}",
                    _ => $"无法核实 UU 串流状态，本次已跳过恢复（0x{ex.HResult:X8}）。"
                });
        }
        finally
        {
            // 恢复失败时也要接回本次主动断开的 RDP。手动断开和取消优先于这次重连。
            if (reconnect && !token.IsCancellationRequested && ReferenceEquals(_running, operation))
                await ResumeAsync(target, token, online ? PreviewProgress.ResumeRemote("UU 远程", uuConfirmed) : new("正在连接子会话"));
            if (ReferenceEquals(_running, operation))
            {
                _running = null;
                CheckingToDesk = false;
                AssistantRequest = false;
                CheckingFirstLogin = false;
                if (isToDesk) _nextToDeskCheck = Environment.TickCount64 + 2000;
                else _nextCheck = Environment.TickCount64 + 5000;
                Progress = null;
            }
        }
    }

    /// <summary>手机保持连接。只断开本窗口的 RDP，等 ToDesk 自己切换桌面，再连回原来的子会话。</summary>
    private async Task RestoreToDeskAsync(RemoteTarget target, CancellationToken token, bool observeOnly, bool manual)
    {
        var worker = await FindToDeskChildAsync(target, token, observeOnly, manual);
        if (worker == null) return;
        token.ThrowIfCancellationRequested();
        if (host.ReadLink(target) != RemoteLink.Connected) return;
        Progress = PreviewProgress.PrepareRemote("ToDesk");
        host.Report("检测到 ToDesk 连入子会话，正在临时断开 RDP，保留子会话。", LogLevel.Info);
        _lastToDeskAttempt = worker;
        _waitingForToDeskEnd = true;
        host.Disconnect(target);
        RemoteStream? desktop = null;
        bool connected;
        try
        {
            if (!await WaitForDisconnectAsync(target, token)) return;
            token.ThrowIfCancellationRequested();
            Progress = PreviewProgress.RestoreToDesk;
            desktop = await WaitForToDeskAsync(target, worker, token);
        }
        finally
        {
            // 即使观察超时，也要尝试接回刚才断开的预览。用户主动取消时保持断开。
            connected = !token.IsCancellationRequested &&
                await ResumeAsync(target, token, PreviewProgress.ResumeRemote("ToDesk", desktop != null));
        }

        // 手机可能在下一轮检查前结束远控又重新连接。先确认 RDP 连回后这次远控仍在主桌面。
        if (!connected || desktop == null) return;
        var current = await InspectToDeskAsync(token);
        token.ThrowIfCancellationRequested();
        ToDeskStream = current;
        if (current == desktop) _waitingForToDeskEnd = false;
    }

    /// <summary>同一条远控只尝试一次。交接失败后，即使 ToDesk 立即重建子进程，也要等远控结束才重新尝试。</summary>
    private async Task<RemoteStream?> FindToDeskChildAsync(RemoteTarget target, CancellationToken token, bool observeOnly, bool manual)
    {
        var expected = manual ? ToDeskStream : null;
        var worker = await InspectToDeskAsync(token);
        token.ThrowIfCancellationRequested();
        ToDeskStream = worker;
        if (expected != null && expected != worker) return null;
        if (_sampleToDesk) { _keepToDesk = worker; _sampleToDesk = false; }
        if (_keepToDesk != worker) _keepToDesk = null;
        if (worker == null || worker.Session == target.Parent)
        {
            _waitingForToDeskEnd = false;
            _toDeskWarning = null;
            return null;
        }
        if (worker.Session != target.Child || observeOnly || (!manual &&
            (Pause.Paused || worker == _keepToDesk || _waitingForToDeskEnd || worker == _lastToDeskAttempt))) return null;
        await _delay(750, token);
        return await InspectToDeskAsync(token) == worker ? worker : null;
    }

    /// <summary>已有的主桌面窗口和原进程退出都不足以确认切换。等待同一个服务在主桌面新建稳定的远控进程。</summary>
    private async Task<RemoteStream?> WaitForToDeskAsync(RemoteTarget target, RemoteStream worker, CancellationToken token)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(10000);
        RemoteStream? candidate = null;
        for (int i = 0; i < 18; i++)
        {
            await _delay(500, wait.Token);
            if (host.ReadLink(target) != RemoteLink.Disconnected) return null;
            var current = await InspectToDeskAsync(wait.Token);
            wait.Token.ThrowIfCancellationRequested();
            if (current != null && current == candidate && current.ServiceId == worker.ServiceId &&
                current.Session == target.Parent && current.Created > worker.Created)
            {
                host.Report("已在主桌面检测到新的 ToDesk 远控进程，正在连回子会话。", LogLevel.Info);
                return current;
            }
            candidate = current;
        }
        host.Report("未能确认 ToDesk 已回到主桌面，请检查远端画面。", LogLevel.Warning);
        return null;
    }

    /// <summary>查询超时后将预览交回窗口，后台迟到的结果没有断开权限。</summary>
    private async Task<RemoteStream?> InspectToDeskAsync(CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(4000);
        return await _toDesk.InspectAsync(limit.Token).WaitAsync(limit.Token);
    }

    /// <summary>分别限制请求退出和等待重建的总时间，避免系统查询缓慢使预览一直停在断开状态。</summary>
    private async Task<bool> RestoreStreamAsync(RemoteTarget target, RemoteStream stream, CancellationToken token)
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
        return await WaitForMainDesktopAsync(target, stream, wait.Token);
    }

    /// <summary>等待新实例在主桌面稳定运行。新实例仍在子会话时只提示，留给用户手动重试。</summary>
    private async Task<bool> WaitForMainDesktopAsync(RemoteTarget target, RemoteStream previous, CancellationToken token)
    {
        RemoteStream? candidate = null;
        for (int i = 0; i < 20; i++)
        {
            await _delay(500, token);
            if (host.ReadLink(target) != RemoteLink.Disconnected) return false;
            var current = await InspectAsync(token);
            if (current != null && current != previous && current == candidate)
            {
                if (current.Session == target.Parent)
                {
                    UuStream = current;
                    // 连回子会话时，UU 有可能立即再切过去。等重连后也采到主桌面才解除自动重试限制。
                    _pending = _deferred = null;
                    _lastWarning = null;
                    host.Report("UU 串流已在主桌面重新启动。", LogLevel.Info);
                    // 有的设备在串流启动期间就会改变分辨率，先补查一次，再等待手机重连时的系统通知。
                    _display.Arm(target, current);
                    _ = DisplayChangedAsync();
                    return true;
                }
                _attempted = (target, current.ServiceId);
                Warn("UU 串流未回到主桌面，已停止本次自动恢复。");
                return false;
            }
            candidate = current;
        }
        Warn("等待 UU 串流恢复超时，请检查 UU 远程是否正常运行。");
        return false;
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
        Warn("未能确认原子会话已断开，已跳过本次远控恢复。");
        return false;
    }

    /// <summary>只对已核验的原目标提交重连，等待登录结果。人工解锁或登录仍使用现有 RDP 界面。</summary>
    private async Task<bool> ResumeAsync(RemoteTarget target, CancellationToken token, PreviewProgress progress)
    {
        try
        {
            if (host.ReadLink(target) != RemoteLink.Disconnected)
            {
                Warn("原子会话状态发生变化，已取消自动重连。");
                return false;
            }
            token.ThrowIfCancellationRequested();
            Progress = progress;
            host.Reconnect(target);
            for (int i = 0; i < 60; i++)
            {
                await _delay(500, token);
                var state = host.ReadLink(target);
                if (state == RemoteLink.Connected)
                {
                    host.Report($"已连回子会话 {target.Child.Value}。", LogLevel.Info);
                    return true;
                }
                if (state == RemoteLink.Invalid || (i > 2 && state == RemoteLink.Disconnected)) break;
            }
            Warn("子会话尚未就绪，请检查登录画面或手动连接。");
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) Warn($"未能连回原子会话。{ex.Message}");
        }
        return false;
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
        CheckingToDesk = false;
        AssistantRequest = false;
        CheckingFirstLogin = false;
        UuStream = ToDeskStream = null;
        Progress = null;
        ClearPending();
        _nextCheck = 0;
        running?.Cancel();
    }
}
