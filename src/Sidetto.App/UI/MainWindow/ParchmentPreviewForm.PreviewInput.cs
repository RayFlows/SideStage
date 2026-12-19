/*
 * 文件职责：把预览面板的可见性、焦点和已核验目标交给快捷键与游戏鼠标模块。
 * 操作边界：窗口只负责收集界面状态和呈现结果，不持有代理、管道或异步任务。
 */
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.App;

internal sealed partial class ParchmentPreviewForm
{
    private readonly ChildShortcutBinding _childShortcut = new();
    private readonly GameMouseController _gameMouse = new();
    private readonly System.Windows.Forms.Timer _inputTimer = new() { Interval = 35 };
    private bool _returnFocusPending;

    /// <summary>供实机验收核对子会话实际确认的按键，不把本机选择视为已注册。</summary>
    internal IReadOnlyList<Keys> RegisteredChildShortcuts => _childShortcut.Registered;

    /// <summary>供实机验收读取当前代理的位移回执，断开后不保留旧连接。</summary>
    internal ChildMouseRelay? MouseRelay => (_gameMouse.Channel as GameMouseChannel)?.Relay;

    /// <summary>连接期间轮询 ActiveX 内部焦点；代理结果只更新所属窗口的开关和状态。</summary>
    private void InitializePreviewInput()
    {
        _workspace!.Controls.Add(_watchSurface);
        _watchSurface.MouseUp += WatchSurfaceClicked;
        _previewPanel.PreviewControl.SizeChanged += (_, _) => PositionWatchSurface();
        _previewPanel.PreviewControl.LocationChanged += (_, _) => PositionWatchSurface();
        _workspace.Resize += (_, _) => PositionWatchSurface();
        _childShortcut.Pressed += key =>
        {
            if (HasPreviewFocus()) InvokeShortcut(_shortcuts.FirstOrDefault(item => item.Active == key));
        };
        _childShortcut.ErrorChanged += () =>
        {
            if (Disposing || IsDisposed) return;
            if (_childShortcut.Error is { } error) AppendLog(error, LogLevel.Warning);
            RefreshHotkeyCaption();
        };
        _gameMouse.Started += () =>
        {
            AppendLog("鼠标转发已就绪，游戏鼠标模式已开启。");
            if (_mouseFeedback is { } message) ShowShortcutResult(message, ShortcutIcon.Mouse);
            _mouseFeedback = null;
        };
        _gameMouse.Failed += error =>
        {
            if (Disposing || IsDisposed) return;
            // 代理已经停止。只撤下本窗口的运行状态，下次启动仍按用户的选择尝试连接。
            if (_relativeMouseToggle != null)
            {
                _relativeMouseToggle.CheckedChanged -= ChangeRelativeMouse;
                try { _relativeMouseToggle.Checked = false; }
                finally { _relativeMouseToggle.CheckedChanged += ChangeRelativeMouse; }
            }
            AppendLog($"游戏鼠标模式已关闭。{error.GetBaseException().Message}", LogLevel.Warning);
            _mouseFeedback = null;
            ShowShortcutResult("游戏鼠标已停止", ShortcutIcon.Warning);
        };
        _inputTimer.Tick += (_, _) => SyncPreviewInput();
        _inputTimer.Enabled = _keepPreviewRunning;
    }

    /// <summary>收起外展侧栏时，焦点先回到画面，侧栏随后才隐藏。此时子会话收到的快捷键已经属于当前预览。</summary>
    internal bool HasPreviewFocus() => !IsDisposed && !Disposing && !_confirmingClose && Enabled &&
        !_drawerOpen && _centerCard?.Visible == false && _reconnectSurface?.Visible != true &&
        PreviewInputFocus.Inside(this, _previewPanel.PreviewControl);

    /// <summary>侧栏完全收回后再锁定鼠标，避免收起动画中途把指针拉回画面。</summary>
    internal bool CanCaptureGameMouse() => _settingsDrawer?.Visible == false && HasPreviewFocus();

    /// <summary>收起设置时先由主窗接收快捷键，避免一次组合键的修饰键与主键分属两个桌面。</summary>
    private void ReturnFocusAfterDrawer()
    {
        ActiveControl = null;
        _returnFocusPending = true;
    }

    /// <summary>沿用输入轮询。用户已选中其他控件、离开窗口或切换到观看模式时，取消这次焦点交还。</summary>
    private void CompleteFocusReturn()
    {
        if (!_returnFocusPending) return;
        if (!Focused || !_desktopReady || _drawerOpen || _watchGuard || _confirmingClose || !Enabled)
        {
            _returnFocusPending = false;
            return;
        }
        if (ModifierKeys != Keys.None) return;
        _returnFocusPending = false;
        _previewPanel.PreviewControl.Focus();
    }

    /// <summary>在相同的连接快照下更新快捷键订阅和指针范围；不因临时失焦撤销快捷键。</summary>
    private void SyncPreviewInput()
    {
        CompleteFocusReturn();
        var preview = _previewPanel.PreviewControl;
        _childShortcut.Sync(_desktopReady && preview.LoginCompleted ? preview.VerifiedConnectionTarget : null,
            _shortcuts[0].Active, _shortcuts[1].Active, _shortcuts[2].Active);
        if (_gameMouse.Channel != null) _gameMouse.SyncCapture(this, preview, CanCaptureGameMouse());
    }

    /// <summary>仅将已登录、已核验且允许输入的目标交给游戏鼠标模块。</summary>
    private void SyncGameMouse()
    {
        var preview = _previewPanel.PreviewControl;
        bool requested = !_watchGuard && _desktopReady && _relativeMouseToggle?.Checked == true && preview.LoginCompleted && preview.Enabled &&
            preview.GetConnectionState() == RdpPreviewConnectionState.Connected;
        _gameMouse.Sync(requested ? preview.VerifiedConnectionTarget : null);
    }

    /// <summary>切出窗口或打开侧栏时立即归还光标，不等待下一次焦点轮询。</summary>
    private void ReleasePreviewInput()
    {
        _returnFocusPending = false;
        _gameMouse.Channel?.Release();
    }
}
