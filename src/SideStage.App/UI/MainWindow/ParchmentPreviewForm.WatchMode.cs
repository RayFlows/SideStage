/*
 * 文件职责：把当前会话的观看开关、游戏鼠标和快捷键反馈同步到已核验的 RDP 桌面。
 * 连接边界：只在登录完成后恢复选择，登录和解锁期间保留 Windows 自己的输入。
 * 失败处理：单独记录正在保护的画面和已确认的观看状态，确认失败时保留操作入口供用户恢复。
 * 原生输入窗口与组合键切换方案来自 underwater133 的 SideStage PR #18。
 */
using SideStage.Input;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    private readonly WatchSurface _watchSurface = new();
    private SettingsSwitch? _watchSwitch;
    private ShortcutBanner? _shortcutBanner;
    private bool _desktopReady, _watching, _watchGuard, _modeDialogOpen;
    private bool _clickReminded, _pauseReminded;
    private int _watchGeneration;
    private string? _mouseFeedback;

    /// <summary>当前会话里的第一项。只在实际拦截结果读回后更新开关。</summary>
    private SettingsSwitch CreateWatchSwitch()
    {
        _watchSwitch = new SettingsSwitch("观看模式", _bodyFont) { AutoCheck = false, Enabled = false };
        _watchSwitch.Click += (_, _) => ChangeWatchMode(!_watchGuard, shortcut: false);
        _commandHints.SetToolTip(_watchSwitch, "保持画面刷新，暂停向子会话传递本机键盘和鼠标操作。");
        return _watchSwitch;
    }

    /// <summary>同一桌面每次登录只自动应用一次。切回 Windows 登录画面时撤销原先的输入限制。</summary>
    private void SyncWatchMode(bool showDesktop)
    {
        var preview = _previewPanel.PreviewControl;
        bool ready = showDesktop && !preview.DisconnectPending && preview.LoginCompleted && preview.VerifiedConnectionTarget.HasValue &&
            !_previewPanel.IsPresentingChildSignIn;
        _watchSwitch!.Enabled = ready;
        if (!ready)
        {
            _returnFocusPending = false;
            if (_watchGuard && showDesktop && !preview.DisconnectPending && _previewPanel.IsPresentingChildSignIn)
                preview.SetInputBlocked(false);
            if (_desktopReady || _watchGuard)
            {
                _desktopReady = false;
                _mouseFeedback = null;
                _shortcutBanner?.Dismiss();
                UpdateWatchDisplay(false, false);
            }
            return;
        }

        if (_modeDialogOpen || (_desktopReady && (!_watching || preview.InputBlocked))) return;
        _desktopReady = true;
        if (_previewPreferences.WatchMode) ChangeWatchMode(true, shortcut: false);
        else if (preview.InputBlocked || _watchGuard) ChangeWatchMode(false, shortcut: false);
    }

    /// <summary>切换时先释放本机捕获和焦点，再由库确认输入窗口及系统组合键的归属。</summary>
    private void ChangeWatchMode(bool enabled, bool shortcut)
    {
        if (!_desktopReady || _modeDialogOpen || Disposing || IsDisposed) return;
        var preview = _previewPanel.PreviewControl;
        if (preview.DisconnectPending || !preview.LoginCompleted) return;
        int generation = _watchGeneration;
        bool resumeMouse = _relativeMouseToggle?.Checked == true;
        _mouseFeedback = null;
        _gameMouse.Stop();
        // 先让 ActiveX 收到失焦通知以结束原有的按键和指针操作，再禁用内部输入窗口。
        if (enabled && (preview.ContainsFocus || HasPreviewFocus())) ActiveControl = null;
        bool success = preview.SetInputBlocked(enabled);
        // 切换焦点和调用 ActiveX 都可能触发断开回调。旧连接的结果不能更新下一次登录的状态。
        if (generation != _watchGeneration || preview.DisconnectPending || !preview.LoginCompleted) return;
        UpdateWatchDisplay(success ? enabled : preview.InputBlocked, !success || enabled);
        if (!success)
        {
            string reason = preview.LastInputBlockFailure ?? "无法确认 RDP 输入窗口状态。";
            AppendLog($"切换观看模式失败。{reason}", LogLevel.Error);
            PostModeDialog(() => PaperDialog.Tell(this, "切换观看模式失败",
                $"{reason}\n请在「当前会话」中重试恢复控制。", error: true));
            return;
        }

        if (_previewPreferences.WatchMode != enabled && !_previewPreferences.SaveWatchMode(enabled))
            AppendLog("本次观看模式已生效，无法保存到下次连接。", LogLevel.Warning);
        AppendLog(enabled ? "已开启观看模式，暂停传递本机键鼠输入。" : "已恢复控制。");
        if (enabled)
        {
            if (resumeMouse && !_pauseReminded && !_previewPreferences.HideMousePauseReminder)
                PostModeDialog(() => ShowWatchReminder(mousePause: true));
            else if (shortcut) ShowShortcutResult("已开启观看模式", ShortcutIcon.Watch);
        }
        else
        {
            if (shortcut && resumeMouse) _mouseFeedback = "已恢复控制和游戏鼠标";
            else if (shortcut) ShowShortcutResult("已恢复控制", ShortcutIcon.Control);
            SyncGameMouse();
        }
    }

    /// <summary>只有原生输入状态经过确认后才绘制标题标记。失败时点击开关可重试恢复输入。</summary>
    private void UpdateWatchDisplay(bool watching, bool guard)
    {
        _watchGeneration++;
        _watching = watching;
        _watchGuard = guard;
        _clickReminded = false;
        _watchSwitch!.Checked = watching;
        _watchSwitch.Text = guard && !watching ? "恢复控制（状态未确认）" : "观看模式";
        if (_relativeMouseToggle != null)
        {
            _relativeMouseToggle.Enabled = !guard && _desktopReady;
            _commandHints.SetToolTip(_relativeMouseToggle, guard ? "退出观看模式后可使用游戏鼠标。" :
                "转视角时跟随游戏锁定鼠标，打开菜单后可自由移动。按住 Alt 可移出画面。");
        }
        if (guard) FocusWatchSurface();
        else _watchSurface.Visible = false;
        Invalidate(new Rectangle(0, 0, ClientSize.Width, Padding.Top));
    }

    /// <summary>把接收层放在远程画面正上方，保留内侧设置页和收起按钮的层级。</summary>
    private void FocusWatchSurface()
    {
        if (_workspace == null || _watchSurface.Visible || _centerCard?.Visible == true) return;
        PositionWatchSurface();
        _watchSurface.PlaceAbove(_previewPanel);
        _watchSurface.Visible = true;
        if (!_drawerOpen && ContainsFocus) _watchSurface.Focus();
    }

    /// <summary>按实际可见的 RDP 区域裁切，在一比一模式滚动画面时跟随视口。</summary>
    private void PositionWatchSurface()
    {
        if (!_watchGuard || _workspace == null || !_workspace.IsHandleCreated || Disposing || IsDisposed) return;
        Rectangle visible = PreviewMouseCapture.VisibleBounds(_previewPanel.PreviewControl);
        if (visible.Width <= 0 || visible.Height <= 0) return;
        _watchSurface.Bounds = _workspace.RectangleToClient(visible);
    }

    /// <summary>等误触的鼠标按键抬起再提示，避免按下过程跨过模态窗口。</summary>
    private void WatchSurfaceClicked(object? sender, MouseEventArgs args)
    {
        if (!_watching || _clickReminded || _previewPreferences.HideWatchClickReminder) return;
        _clickReminded = true;
        PostModeDialog(() => ShowWatchReminder(mousePause: false));
    }

    /// <summary>离开本轮状态更新后再进入模态循环，忽略来自旧连接或上一次切换的弹窗。</summary>
    private void PostModeDialog(Action show)
    {
        int generation = _watchGeneration;
        BeginInvoke(() =>
        {
            if (IsDisposed || Disposing || _modeDialogOpen || !Enabled || generation != _watchGeneration ||
                _previewPanel.PreviewControl.DisconnectPending) return;
            _modeDialogOpen = true;
            _shortcutBanner?.Dismiss();
            try { show(); }
            finally { _modeDialogOpen = false; }
        });
    }

    /// <summary>首次暂停游戏鼠标和首次误触分别记忆选择。恢复操作只对刚才看到的连接生效。</summary>
    private void ShowWatchReminder(bool mousePause)
    {
        if (mousePause) _pauseReminded = true;
        int generation = _watchGeneration;
        var chord = _shortcuts[1].Active;
        string way = chord == Keys.None ? "在高级设置中关闭观看模式" :
            $"在高级设置中关闭观看模式，或按 {SettingsHotkey.Describe(chord)} 恢复控制";
        using var dialog = new PaperDialog(Program.DisplayName, mousePause ? "游戏鼠标已暂停" : "当前处于观看模式",
            mousePause ? "观看模式下会自动暂停游戏鼠标，退出观看模式后将自动恢复。" :
            $"您的键盘和鼠标操作不会传递至子会话。\n\n您可以{way}。");
        var remember = new CheckBox { Text = "不再提示", AutoSize = true, FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, Margin = new Padding(0, 16, 0, 0) };
        dialog.AddOptions(remember);
        if (!mousePause) dialog.AddAction("恢复控制", DialogResult.Yes, accent: true);
        var dismiss = dialog.AddAction("知道了", DialogResult.Cancel, accent: mousePause);
        dialog.AcceptButton = dialog.CancelButton = dismiss;
        dialog.ActiveControl = dismiss;
        bool resume = dialog.ShowDialog(this) == DialogResult.Yes;
        if (remember.Checked && !_previewPreferences.SuppressReminder(mousePause))
            AppendLog("未能保存「不再提示」的选择。", LogLevel.Warning);
        if (resume && IsHandleCreated) BeginInvoke(() =>
        {
            if (generation == _watchGeneration && _watching) ChangeWatchMode(false, shortcut: false);
        });
    }

    /// <summary>仅在可操作的子会话中响应快捷键，避免未连接时意外改变下次登录偏好。</summary>
    private void ToggleWatchFromHotkey()
    {
        if (_desktopReady) ChangeWatchMode(!_watchGuard, shortcut: true);
        else ShowShortcutResult("请先登录子会话", ShortcutIcon.Warning);
    }

    /// <summary>游戏鼠标成功开启的反馈由握手回调发送。观看时不会改写暂停前的选择。</summary>
    private void ToggleMouseFromHotkey()
    {
        if (!_desktopReady || _watchGuard || _relativeMouseToggle == null)
        {
            ShowShortcutResult(_watchGuard ? "请先退出观看模式" : "请先登录子会话", ShortcutIcon.Warning);
            return;
        }
        bool enable = !_relativeMouseToggle.Checked;
        _mouseFeedback = enable ? "游戏鼠标已开启" : null;
        _relativeMouseToggle.Checked = enable;
        if (!enable) ShowShortcutResult("游戏鼠标已关闭", ShortcutIcon.MouseOff);
    }

    /// <summary>两种切换共用同一条提示。后台保留连接时保持原窗口位置与前台输入焦点。</summary>
    private void ShowShortcutResult(string text, ShortcutIcon icon)
    {
        if (_workspace == null || !_workspace.Visible || _backgroundWindow is { IsDisposed: false } ||
            WindowState == FormWindowState.Minimized || Disposing || IsDisposed) return;
        try
        {
            _shortcutBanner ??= new ShortcutBanner(_workspace);
            _shortcutBanner.ShowResult(text, icon);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            _shortcutBanner?.Dispose();
            _shortcutBanner = null;
            AppendLog($"快捷键提示无法显示：{error.Message}", LogLevel.Warning);
        }
    }
}
