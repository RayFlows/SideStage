/*
 * 文件职责：把预览面板的可见性、焦点和已核验目标交给快捷键与游戏鼠标模块。
 * 操作边界：窗口只负责收集界面状态和呈现结果，不持有代理、管道或异步任务。
 */
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private readonly ChildShortcutBinding _childShortcut = new();
    private readonly GameMouseController _gameMouse = new();
    private readonly System.Windows.Forms.Timer _inputTimer = new() { Interval = 35 };

    /// <summary>供实机验收核对子会话实际确认的按键，不把本机选择视为已注册。</summary>
    internal Keys RegisteredChildShortcut => _childShortcut.Registered;

    /// <summary>供实机验收读取当前代理的位移回执，断开后不保留旧连接。</summary>
    internal ChildMouseRelay? MouseRelay => (_gameMouse.Channel as GameMouseChannel)?.Relay;

    /// <summary>连接期间轮询 ActiveX 内部焦点；代理结果只更新所属窗口的开关和状态。</summary>
    private void InitializePreviewInput()
    {
        _childShortcut.Pressed += () => { if (HasPreviewFocus()) OpenSettingsFromHotkey(); };
        _childShortcut.ErrorChanged += () =>
        {
            if (Disposing || IsDisposed) return;
            if (_childShortcut.Error is { } error) AppendLog(error, LogLevel.Warning);
            RefreshHotkeyCaption();
        };
        _gameMouse.Started += () => AppendLog("鼠标转发已就绪，游戏鼠标模式已开启。");
        _gameMouse.Failed += error =>
        {
            if (Disposing || IsDisposed) return;
            if (_relativeMouseToggle != null) _relativeMouseToggle.Checked = false;
            AppendLog($"游戏鼠标模式已关闭。{error.GetBaseException().Message}", LogLevel.Warning);
        };
        _inputTimer.Tick += (_, _) => SyncPreviewInput();
        _inputTimer.Enabled = _keepPreviewRunning;
    }

    /// <summary>仅在本宿主的 RDP 原生画面位于前台且侧栏收起时接受游戏输入。</summary>
    private bool HasPreviewFocus() => !IsDisposed && !Disposing && !_confirmingClose && Enabled &&
        _settingsDrawer?.Visible == false && _centerCard?.Visible == false &&
        PreviewInputFocus.Inside(this, _previewPanel.PreviewControl);

    /// <summary>在相同的连接快照下更新快捷键订阅和指针范围；不因临时失焦撤销快捷键。</summary>
    private void SyncPreviewInput()
    {
        var preview = _previewPanel.PreviewControl;
        _childShortcut.Sync(preview.LoginCompleted ? preview.VerifiedConnectionTarget : null,
            _hotkeyUnavailable ? Keys.None : _previewPreferences.OpenSettingsKey);
        if (_gameMouse.Channel != null) _gameMouse.SyncCapture(this, preview, HasPreviewFocus());
    }

    /// <summary>仅将已登录、已核验且允许输入的目标交给游戏鼠标模块。</summary>
    private void SyncGameMouse()
    {
        var preview = _previewPanel.PreviewControl;
        bool requested = _relativeMouseToggle?.Checked == true && preview.LoginCompleted && preview.Enabled &&
            preview.GetConnectionState() == RdpPreviewConnectionState.Connected;
        _gameMouse.Sync(requested ? preview.VerifiedConnectionTarget : null);
    }

    /// <summary>切出窗口或打开侧栏时立即归还光标，不等待下一次焦点轮询。</summary>
    private void ReleasePreviewInput() => _gameMouse.Channel?.Release();
}
