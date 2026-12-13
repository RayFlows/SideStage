/*
 * 文件职责：按本机前台焦点协调远程画面的快捷键、光标和会话内鼠标代理。
 * 每次开启模式创建独立的取消范围，旧会话的异步结果不能重新打开已关闭的模式。
 */
using SideStage.Windows.RemoteDesktop;
using SideStage.Core.Sessions;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private readonly PreviewMouseCapture _mouseCapture = new();
    private ChildMouseRelay? _mouseRelay;
    private (SessionId, Keys, Keys)? _shortcutBinding;
    private CancellationTokenSource? _shortcutStop;
    private string? _childShortcutError;
    private string? _toggleChildShortcutError;
    internal Keys RegisteredChildShortcut { get; private set; }
    private System.Windows.Forms.Timer? _inputTimer;
    private bool _mouseReady;

    /// <summary>只在连接期间轮询焦点。ActiveX 线程内部的焦点变化没有对应的 WinForms 事件。</summary>
    private void InitializePreviewInput()
    {
        _inputTimer = new() { Interval = 35 };
        _inputTimer.Tick += (_, _) => SyncPreviewInput();
        _inputTimer.Enabled = _keepPreviewRunning;
    }

    /// <summary>仅当属于本宿主的 RDP 原生窗口位于前台且设置侧栏已收起时接管游戏输入。</summary>
    private bool HasPreviewFocus() => !IsDisposed && !_confirmingClose && Enabled && _settingsDrawer?.Visible == false
        && _centerCard?.Visible == false && PreviewInputFocus.Inside(this, _previewPanel.PreviewControl);

    /// <summary>处理 Alt 临时释放和远程窗口内部焦点变更，并在登记原始鼠标失败时恢复普通模式。</summary>
    private void SyncPreviewInput()
    {
        SyncChildShortcut();
        try
        {
            if (_mouseReady && !_watchModeDesired && HasPreviewFocus()
                && !PreviewMouseCapture.AltDown && _mouseRelay is { } relay)
            {
                var preview = _previewPanel.PreviewControl;
                Point? anchor = relay.RefreshCursorLock(preview.RectangleToScreen(preview.ClientRectangle));
                if (!_mouseCapture.Start(this, preview, anchor)) relay.Clear();
            }
            else ReleaseMouseCapture();
        }
        catch (System.ComponentModel.Win32Exception ex) { ReportMouseFailure(ex); }
    }

    /// <summary>切换窗口、进入侧栏或暂停时释放光标并丢弃尚未发送的位移。</summary>
    private void ReleaseMouseCapture()
    {
        _mouseCapture?.Dispose();
        _mouseRelay?.Clear();
    }

    /// <summary>立即释放当前画面临时使用的输入资源。</summary>
    private void ReleasePreviewInput()
    {
        ReleaseMouseCapture();
    }

    /// <summary>
    /// 子会话与父桌面各注册同一组快捷键。控制模式下按键会被 RDP 送入子会话，
    /// 因此打开设置和切换模式都要在子会话内监听；换键、重连或关闭时整体重建。
    /// </summary>
    private async void SyncChildShortcut()
    {
        var preview = _previewPanel.PreviewControl;
        Keys settingsKeys = _previewPreferences.OpenSettingsKey;
        Keys toggleKeys = _previewPreferences.WatchModeToggleKey;
        if (!preview.LoginCompleted || preview.VerifiedConnectionTarget is not { } target
            || (settingsKeys == Keys.None && toggleKeys == Keys.None))
        {
            StopChildShortcut();
            return;
        }
        if (_shortcutBinding == (target, settingsKeys, toggleKeys)) return;
        StopChildShortcut();
        _shortcutBinding = (target, settingsKeys, toggleKeys);
        using var stop = new CancellationTokenSource();
        _shortcutStop = stop;
        try
        {
            // 在 UI 线程再次核对订阅。用户可能已经换键、切走或打开了模态窗口。
            var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("没有可用的窗口消息循环。");
            await ChildSessionShortcut.ListenAsync(target, settingsKeys, toggleKeys,
                fired => ui.Post(_ =>
                {
                    if (_shortcutStop != stop || !HasPreviewFocus()) return;
                    if (fired == settingsKeys) OpenSettingsFromHotkey();
                    else ToggleWatchModeFromHotkey();
                }, null),
                () => ui.Post(_ =>
                {
                    if (_shortcutStop == stop) RegisteredChildShortcut = settingsKeys;
                }, null), stop.Token);
        }
        catch (Exception) when (stop.IsCancellationRequested) { /* 断线、换键或关闭宿主。 */ }
        catch (Exception ex)
        {
            if (_shortcutStop == stop)
            {
                RegisteredChildShortcut = Keys.None;
                _childShortcutError = $"远程画面内的快捷键不可用。{ex.Message}";
                _toggleChildShortcutError = _childShortcutError;
                AppendLog(_childShortcutError, LogLevel.Warning);
                RefreshHotkeyCaption();
            }
        }
        finally { if (_shortcutStop == stop) _shortcutStop = null; }
    }

    /// <summary>使排队中的旧通知失效，再释放子会话的热键注册。</summary>
    private void StopChildShortcut()
    {
        _shortcutBinding = null;
        RegisteredChildShortcut = Keys.None;
        if (_childShortcutError != null || _toggleChildShortcutError != null)
        {
            _childShortcutError = null;
            _toggleChildShortcutError = null;
            if (!Disposing && !IsDisposed) RefreshHotkeyCaption();
        }
        var stop = _shortcutStop;
        _shortcutStop = null;
        stop?.Cancel();
    }

    /// <summary>代理确认桌面可接收鼠标后才允许捕获。关闭开关期间完成的旧握手自动作废。</summary>
    private async void StartMouseRelayIfReady()
    {
        var control = _previewPanel.PreviewControl;
        // 观看模式不启动相对输入：本机键鼠整体隔离，捕获与转发都必须停下。
        if (_mouseRelay != null || _watchModeDesired || _relativeMouseToggle?.Checked != true || !control.LoginCompleted ||
            !control.Enabled || control.GetConnectionState() != RdpPreviewConnectionState.Connected ||
            control.VerifiedConnectionTarget is not { } session) return;
        var relay = new ChildMouseRelay(session, onlyWhenCursorHidden: true);
        _mouseRelay = relay;
        try
        {
            await relay.Ready;
            if (_mouseRelay != relay) return;
            _mouseReady = true;
            AppendLog("鼠标转发已就绪，游戏鼠标模式已开启。");
            await relay.Completion;
        }
        catch (Exception ex)
        {
            if (_mouseRelay == relay && !IsDisposed && !Disposing) ReportMouseFailure(ex);
        }
        finally { if (_mouseRelay == relay) StopMouseRelay(); }
    }

    /// <summary>在日志中说明失败原因，恢复普通模式及对应的开关状态。</summary>
    private void ReportMouseFailure(Exception ex)
    {
        StopMouseRelay();
        if (_relativeMouseToggle != null) _relativeMouseToggle.Checked = false;
        AppendLog($"游戏鼠标模式已关闭。{ex.GetBaseException().Message}", LogLevel.Warning);
    }

    /// <summary>先使旧回调失效，再取消会话内代理，允许用户立即重新开启。</summary>
    private void StopMouseRelay()
    {
        _mouseReady = false;
        var relay = _mouseRelay;
        _mouseRelay = null;
        ReleaseMouseCapture();
        relay?.Dispose();
    }
}
