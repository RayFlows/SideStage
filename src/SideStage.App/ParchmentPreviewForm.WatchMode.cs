/*
 * 文件职责：维护观看/控制模式，并把输入拦截施加到 RDP 原生输入窗口。
 * 边界：只作用于当前连接，不重建连接、不注销会话，画面继续由 RDP 控件刷新。
 * 失败约定：无法确认拦截时保持拦截并把界面回退到真实状态，绝不显示「已切回控制」却仍然点不动。
 */
using SideStage.Core.Sessions;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed partial class ParchmentPreviewForm
{
    // 找不到 RDP 输入窗口时按此间隔重试，避免每次状态轮询都枚举子窗口。
    private const int WatchModeRetryIntervalMs = 1000;

    private Label? _watchModeBadge;
    private SettingsSwitch? _watchModeToggle;
    private bool _watchModeDesired;
    private bool _watchModeDesktopShown;
    private (SessionId? Target, bool Desired) _watchModeSettled;
    private (SessionId? Target, bool Desired, long Tick)? _watchModeAttempt;
    private string? _watchModeLastFailure;
    private string _headerStatus = "本窗口未连接";

    /// <summary>读取上次选择，并创建画布角标。角标只是提示与切换入口，不参与输入拦截。</summary>
    private void InitializeWatchMode()
    {
        RefreshWindowTitle();
        if (_workspace is null) return;

        _watchModeBadge = new Label
        {
            AutoSize = true,
            Padding = new Padding(10, 5, 10, 5),
            BackColor = Color.FromArgb(34, 30, 26),
            ForeColor = Color.FromArgb(240, 231, 214),
            Font = _labelFont,
            Cursor = Cursors.Hand,
            Visible = false,
            AccessibleName = "观看模式，点击切回控制模式",
        };
        _watchModeBadge.Click += (_, _) => SetWatchMode(false);
        _commandHints.SetToolTip(_watchModeBadge, "观看模式：本机键鼠不会送入子会话。点击或按快捷键切回控制模式。");
        _workspace.Controls.Add(_watchModeBadge);
        PositionWatchModeBadge();
        _workspace.Resize += (_, _) => PositionWatchModeBadge();
    }

    /// <summary>把角标固定在画布左上角，并压在原生预览窗口之上。</summary>
    private void PositionWatchModeBadge()
    {
        if (_workspace is null || _watchModeBadge is null) return;
        int inset = LogicalToDeviceUnits(12);
        _watchModeBadge.Location = new Point(inset, inset);
        if (_watchModeBadge.Visible) _watchModeBadge.BringToFront();
    }

    /// <summary>设置侧栏的模式开关，和角标、快捷键共用同一份偏好。</summary>
    private SettingsSwitch CreateWatchModeToggle()
    {
        // 侧栏在工作区布局里创建，早于 InitializeWatchMode；这里先把偏好读进来，开关初始状态才正确。
        _watchModeDesired = _previewPreferences.WatchMode;
        _watchModeToggle = new SettingsSwitch("观看模式（不接收键鼠）", _bodyFont)
        {
            Checked = _watchModeDesired,
        };
        _commandHints.SetToolTip(_watchModeToggle,
            "开启后即使聚焦本窗口，点击、滚轮和键盘也不会送入子会话；画面继续刷新。可用快捷键随时切换。");
        _watchModeToggle.CheckedChanged += ChangeWatchMode;
        return _watchModeToggle;
    }

    /// <summary>用户从开关切换模式。</summary>
    private void ChangeWatchMode(object? sender, EventArgs e)
    {
        if (_watchModeToggle is null) return;
        SetWatchMode(_watchModeToggle.Checked);
    }

    /// <summary>记录模式选择：连接中立即施加，未连接只保存偏好。</summary>
    internal void SetWatchMode(bool enabled)
    {
        bool changed = _watchModeDesired != enabled;
        _watchModeDesired = enabled;
        _watchModeSettled = default;
        _watchModeAttempt = null;
        if (changed)
        {
            _watchModeLastFailure = null;
            if (!_previewPreferences.SaveWatchMode(enabled))
                AppendLog("观看模式已切换，本次修改未能保存。", LogLevel.Warning);
        }

        SyncWatchMode(_watchModeDesktopShown);
        RefreshWatchModeUi();
    }

    /// <summary>
    /// 按当前连接状态施加或撤销拦截。登录画面阶段不施加，避免阻止用户在预览内登录。
    /// </summary>
    /// <param name="showDesktop">预览已经显示经过核验的子会话桌面。</param>
    private void SyncWatchMode(bool showDesktop)
    {
        _watchModeDesktopShown = showDesktop;
        ChildSessionPreviewControl control = _previewPanel.PreviewControl;
        if (!showDesktop || _previewPanel.IsPresentingChildSignIn)
        {
            // 画面撤下或进入登录画面后，重连会重建输入窗口；下一轮必须重新施加才算数。
            _watchModeAttempt = null;
            _watchModeSettled = default;
            RefreshWatchModeUi();
            return;
        }

        // 观看模式必须等登录完成后再阻断，否则用户无法在预览里输入密码或解锁。
        if (_watchModeDesired && !control.LoginCompleted) return;

        SessionId? target = control.VerifiedConnectionTarget;
        if (_watchModeSettled == (target, _watchModeDesired) && control.InputBlocked == _watchModeDesired)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (_watchModeAttempt is { } last && last.Target == target && last.Desired == _watchModeDesired
            && now - last.Tick < WatchModeRetryIntervalMs)
        {
            return;
        }

        _watchModeAttempt = (target, _watchModeDesired, now);
        if (ApplyWatchMode(control))
        {
            _watchModeSettled = (target, _watchModeDesired);
        }
    }

    /// <summary>施加一次拦截并读回结果；失败时保留拦截，并把界面回退到控件真实状态。</summary>
    /// <returns>已读回目标状态时返回 true。</returns>
    private bool ApplyWatchMode(ChildSessionPreviewControl control)
    {
        bool wanted = _watchModeDesired;
        bool applied = control.SetInputBlocked(wanted);
        if (!applied && _watchModeDesired != control.InputBlocked)
        {
            // 解除拦截失败时控件会退回阻断状态；界面必须跟着退回，否则显示控制模式却不接收输入。
            _watchModeDesired = control.InputBlocked;
        }

        if (applied)
        {
            _watchModeLastFailure = null;
            AppendLog(wanted
                ? "已进入观看模式：本机键鼠不会再送入子会话。"
                : "已回到控制模式，键鼠重新送入子会话。");
        }
        else
        {
            string reason = control.LastInputBlockFailure ?? "未能确认 RDP 输入窗口状态。";
            if (!string.Equals(_watchModeLastFailure, reason, StringComparison.Ordinal))
            {
                _watchModeLastFailure = reason;
                AppendLog(wanted
                    ? $"观看模式未能确认输入拦截：{reason}"
                    : $"切回控制模式失败，仍保持输入拦截：{reason}", LogLevel.Warning);
            }
        }

        RefreshWatchModeUi();
        if (!applied) return false;
        if (_watchModeDesired) StopMouseRelay();
        else StartMouseRelayIfReady();
        return true;
    }

    /// <summary>同步开关、角标和标题栏。未连接时角标保持隐藏，偏好仍然保留。</summary>
    private void RefreshWatchModeUi()
    {
        ChildSessionPreviewControl control = _previewPanel.PreviewControl;
        if (_watchModeToggle is not null && _watchModeToggle.Checked != _watchModeDesired)
        {
            _watchModeToggle.CheckedChanged -= ChangeWatchMode;
            _watchModeToggle.Checked = _watchModeDesired;
            _watchModeToggle.CheckedChanged += ChangeWatchMode;
        }

        if (_watchModeBadge is not null)
        {
            bool blocked = control.InputBlocked;
            _watchModeBadge.Text = blocked
                ? "观看模式 · 点此切回控制"
                : "观看模式（拦截未确认）· 点此切回控制";
            _watchModeBadge.BackColor = blocked
                ? Color.FromArgb(34, 30, 26)
                : Color.FromArgb(122, 62, 30);
            bool show = _watchModeDesired && _watchModeDesktopShown;
            if (_watchModeBadge.Visible != show)
            {
                _watchModeBadge.Visible = show;
                if (show) PositionWatchModeBadge();
            }
        }

        RefreshWindowTitle();
    }

    /// <summary>标题栏追加当前模式，避免用户只凭画面判断状态。</summary>
    private void RefreshWindowTitle(string? status = null)
    {
        if (status is not null) _headerStatus = status;
        Text = _watchModeDesired
            ? $"{Program.DisplayName} — {_headerStatus} · 观看模式"
            : $"{Program.DisplayName} — {_headerStatus}";
    }
}
