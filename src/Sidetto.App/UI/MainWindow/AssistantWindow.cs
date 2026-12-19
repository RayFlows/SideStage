/*
 * 文件职责：在子会话右侧显示 Sidetto 助手。主动连接时展开一次，后续状态变化只更新页面和托盘。
 * 生命周期：最小化和 Alt+F4 都保留托盘入口。主窗口退出、安装更新或 Windows 注销时释放窗口。
 */
namespace Sidetto.App;

internal sealed class AssistantWindow : Form
{
    internal const string Caption = Program.DisplayName + " 助手";
    private readonly NotifyIcon _tray = new();
    private Icon? _attention;
    private readonly ToolTip _hints = new();
    private readonly WindowCaption _caption = new();
    private readonly PaperCommandButton _minimize;
    private readonly Font _heading = TheatreTypography.Create(11, FontStyle.Bold);
    private readonly Font _body = TheatreTypography.Create(11);
    private readonly Font _note = TheatreTypography.Create(9);
    private readonly Font _symbols = new("Segoe MDL2 Assets", 10F);
    private readonly SettingsCaption _connection, _uu, _toDesk, _notice, _activity;
    private readonly SettingsList _restoreUu, _restoreToDesk;
    private readonly SettingsList _pauseList = new();
    private readonly PaperComboBox _pause = new("处理方式");
    private readonly SettingsCaption _pauseTitle;
    private readonly Action<AssistantAction> _send;
    private readonly int _session;
    private BronzeCornerEdges? _edges;
    private bool _closing;
    private (AssistantAction Action, PaperDialog Dialog)? _confirmation;
    private AssistantStatus? _state;
    internal event Action? ShownOnDesktop;

    /// <summary>只在托盘图标上叠加一次黄色提示，不显示气泡或系统通知。</summary>
    private static Icon WithWarning(Icon original)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawIcon(original, new Rectangle(0, 0, 29, 29));
            Point[] triangle = [new(20, 10), new(31, 30), new(9, 30)];
            using var shadow = new Pen(BronzeWindowFrame.OuterInk, 1.5f);
            using var fill = new SolidBrush(Color.FromArgb(255, 201, 77));
            g.FillPolygon(fill, triangle);
            g.DrawPolygon(shadow, triangle);
            g.FillRectangle(Brushes.Black, 19, 17, 3, 7);
            g.FillRectangle(Brushes.Black, 19, 26, 3, 2);
        }
        nint handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint handle);

    /// <summary>顶部沿用主窗口标题栏，下方使用外展设置的纸面和滚动页。</summary>
    internal AssistantWindow(int session, Action<AssistantAction> send)
    {
        _session = session;
        _send = send;
        Program.ApplyIdentity(this);
        Text = Caption;
        FormBorderStyle = FormBorderStyle.None;
        ControlBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = ResizeRedraw = true;
        BackColor = BronzeWindowFrame.OuterInk;
        _tray.Icon = Icon;
        _tray.Text = Caption;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenFromTray(); };
        var paper = new Panel { Dock = DockStyle.Fill, BackColor = SettingsPlacement.WingPaper };
        DrawerMetrics.Bind(paper, () => paper.Padding = DrawerMetrics.Space(paper, 18, 16, 18, 16));
        Controls.Add(paper);
        _minimize = _caption.CreateButton("最小化到系统托盘", "\uE921", (_, _) => MinimizeToTray());
        _hints.SetToolTip(_minimize, _minimize.AccessibleName);
        Controls.Add(_minimize);
        var page = new PaperScrollPage();
        paper.Controls.Add(page);
        var content = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.SuspendLayout();
        _connection = SettingsCaption.Footnote("", _note);
        content.Controls.Add(_connection);
        (_uu, _restoreUu) = AddRemote(content, "UU 远程", RemoteAppIcon.Uu(_symbols), AssistantAction.RestoreUu);
        (_toDesk, _restoreToDesk) = AddRemote(content, "ToDesk", RemoteAppIcon.ToDesk(_symbols), AssistantAction.RestoreToDesk);
        _notice = SettingsCaption.Footnote("", _note);
        DrawerMetrics.Margin(_notice, 12, 12, 12, 8);
        content.Controls.Add(_notice);
        _pauseTitle = Section("自动恢复");
        content.Controls.Add(_pauseTitle);
        _pause.Font = _body;
        AssistantPause.Fill(_pause, Send);
        _pauseList.AddRow(_pause);
        content.Controls.Add(_pauseList);
        content.Controls.Add(Section("活动日志"));
        _activity = SettingsCaption.Footnote("", _note);
        content.Controls.Add(_activity);
        // 状态变化时会隐藏整行，固定行号可以让托盘还原后的小标题仍在对应控件上方。
        content.RowCount = content.Controls.Count;
        for (int i = 0; i < content.RowCount; i++)
        {
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.SetCellPosition(content.Controls[i], new TableLayoutPanelCellPosition(0, i));
        }
        content.ResumeLayout();
        page.SetPageContent(content);
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>自动恢复和日志分组沿用远控标题的字号和行距。</summary>
    private SettingsCaption Section(string text)
    {
        var title = new SettingsCaption { Text = text, AutoSize = true, Font = _heading, ForeColor = PaperFieldSurface.Ink };
        DrawerMetrics.Margin(title, PaperFieldSurface.TextInset, 18, 0, 5);
        return title;
    }

    /// <summary>按远控应用排列当前状态和操作。只有用户点击恢复时才显示提醒。</summary>
    private (SettingsCaption, SettingsList) AddRemote(TableLayoutPanel content, string name,
        RemoteAppIcon icon, AssistantAction action)
    {
        var heading = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Top };
        DrawerMetrics.Margin(heading, 0, 18, 0, 5);
        heading.Controls.Add(icon);
        heading.Controls.Add(new Label { Text = name, Font = _heading, AutoSize = true,
            ForeColor = PaperFieldSurface.Ink, Anchor = AnchorStyles.Left, Margin = Padding.Empty });
        content.Controls.Add(heading);
        var status = SettingsCaption.Footnote("", _note);
        content.Controls.Add(status);
        var list = new SettingsList(topGap: 6);
        list.AddRow(new SettingsActionRow("恢复主桌面…", _body, (_, _) => ConfirmRecovery(name, action)));
        content.Controls.Add(list);
        return (status, list);
    }

    private bool CanRestore(AssistantAction action) => action switch
    {
        AssistantAction.RestoreUu => _state is { Authorized: true, CanRestoreUu: true },
        AssistantAction.RestoreToDesk => _state is { Authorized: true, CanRestoreToDesk: true },
        _ => false
    };

    /// <summary>在子会话内由助手显示确认窗口。阅读期间仍会收到主程序的授权和连接状态更新。</summary>
    private void ConfirmRecovery(string name, AssistantAction action)
    {
        if (_confirmation.HasValue || !CanRestore(action)) return;
        string effect = action == AssistantAction.RestoreUu
            ? $"UU 远程会短暂断开，您可能需要重新连接。\r\n{Program.DisplayName} 会断开并尝试连回原来的子会话。"
            : $"{Program.DisplayName} 会先断开子会话，等 ToDesk 自行切回主桌面后，再尝试连回原来的子会话。";
        using var dialog = new PaperDialog(Caption, $"将 {name} 切回主桌面？",
            $"恢复后，其他设备可以看到并操作您的主桌面。\r\n\r\n{effect}\r\n\r\n" +
            "子会话中的程序会保留，脚本可能暂停。", width: 312);
        dialog.AddConfirmation("立即恢复");
        _confirmation = (action, dialog);
        try
        {
            if (dialog.ShowDialog(this) == DialogResult.OK && _confirmation.HasValue && CanRestore(action))
                Send(action);
        }
        finally { _confirmation = null; }
    }

    /// <summary>连接或授权变化时使旧确认失效，即使同一个应用很快又连到子会话也需要重新确认。</summary>
    private void CancelConfirmation()
    {
        if (_confirmation is not { } pending) return;
        _confirmation = null;
        pending.Dialog.DialogResult = DialogResult.Cancel;
    }

    /// <summary>先准备托盘入口。第一份状态和之后主动连接的请求各展开一次。</summary>
    internal void Start(AssistantStatus state)
    {
        _ = Handle;
        _tray.Visible = true;
        UpdateStatus(state);
    }

    /// <summary>仅主动点击托盘图标才唤起窗口，重复点击沿用同一实例。</summary>
    internal void OpenFromTray()
    {
        if (!Visible) ShowAtEdge();
        Activate();
    }

    /// <summary>屏幕切换或 RDP 分辨率变化时，按当前工作区重新定位，给任务栏留出空间。</summary>
    private void ShowAtEdge()
    {
        PlaceWindow();
        if (Visible) BringToFront();
        else Show();
    }

    /// <summary>根据屏幕实际可用范围确定窗口大小，正文超出窗口时由纸面滚动条承接。</summary>
    private void PlaceWindow(Rectangle? suggested = null)
    {
        var work = (suggested is { } target ? Screen.FromRectangle(target) : Screen.PrimaryScreen!).WorkingArea;
        float scale = DeviceDpi / 96f;
        int edge = BronzeWindowFrame.ContentInset(scale, false, SettingsPlacement.WingPaperInset);
        int gap = LogicalToDeviceUnits(12);
        int width = Math.Min(work.Width - 2 * gap, LogicalToDeviceUnits(SettingsPlacement.WingContentWidth) + 2 * edge);
        int height = Math.Min(work.Height - 2 * gap, LogicalToDeviceUnits(_state is { Authorized: true, Automatic: true } ? 464 : 390));
        int left = suggested.HasValue ? Math.Clamp(suggested.Value.Left, work.Left, work.Right - width) : work.Right - width - gap;
        int top = suggested.HasValue ? Math.Clamp(suggested.Value.Top, work.Top, work.Bottom - height) : work.Bottom - height - gap;
        Bounds = new(left, top, width, height);
        int captionHeight = LogicalToDeviceUnits(WindowCaption.HeightDip);
        int buttonWidth = LogicalToDeviceUnits(WindowCaption.ButtonWidthDip);
        Padding = new Padding(edge, edge + captionHeight, edge, edge);
        _minimize.SetBounds(ClientSize.Width - edge - buttonWidth, edge, buttonWidth, captionHeight);
        _edges?.Dispose();
        _edges = new BronzeCornerEdges(Handle, scale);
        Region = _edges.CreateSolidRegion(ClientSize);
        _edges.Place(Bounds, Visible);
    }

    /// <summary>收起助手时一并取消未提交的恢复确认。</summary>
    internal void MinimizeToTray()
    {
        CancelConfirmation();
        Hide();
        // 直接隐藏整个窗口时，按钮可能收不到鼠标移出消息。
        _minimize.SetHovered(false);
    }

    /// <summary>只有新的展开请求会改变可见性，普通的状态刷新保留当前窗口和键盘焦点。</summary>
    internal void UpdateStatus(AssistantStatus state)
    {
        bool open = _state?.OpenRequest != state.OpenRequest;
        _state = state;
        if (_confirmation is { } pending && (open || !CanRestore(pending.Action))) CancelConfirmation();
        _connection.Text = $"子会话 {_session}  ·  {state.Connection}";
        _uu.Text = state.Uu;
        _toDesk.Text = state.ToDesk;
        _restoreUu.Visible = CanRestore(AssistantAction.RestoreUu);
        _restoreToDesk.Visible = CanRestore(AssistantAction.RestoreToDesk);
        _notice.Text = !state.Authorized ? "如需恢复主桌面，请在主桌面以管理员身份运行 Sidetto，并在「子会话助手」中允许恢复。"
            : state.Pause;
        _notice.Visible = _notice.Text.Length != 0;
        _pauseTitle.Visible = state.Authorized && state.Automatic;
        _pauseList.Visible = state.Authorized && state.Automatic;
        AssistantPause.Select(_pause, state.PauseChoice);
        _activity.Text = state.Activity;
        bool attention = state.CanRestoreUu || state.CanRestoreToDesk;
        _tray.Icon = attention ? _attention ??= WithWarning(Icon!) : Icon;
        _tray.Text = attention ? $"{Caption} · 远控位于子会话" : Caption;
        if (open)
        {
            ShowAtEdge();
            if (Visible) ShownOnDesktop?.Invoke();
        }
    }

    /// <summary>助手只提交固定的操作选项。主程序已经退出时一起收回托盘图标。</summary>
    private void Send(AssistantAction action)
    {
        try { _send(action); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { ShutDown(); }
    }

    /// <summary>用户发出的关闭只收进托盘。Windows 注销、关闭系统和主窗口退出正常放行。</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            MinimizeToTray();
        }
        base.OnFormClosing(e);
    }

    /// <summary>主程序已结束本次助手的使用，允许消息循环正常结束。</summary>
    internal void ShutDown()
    {
        _closing = true;
        CancelConfirmation();
        Close();
    }

    /// <summary>标题栏空白处交给系统拖动，系统最小化命令和按钮都收进托盘。</summary>
    protected override void WndProc(ref Message m)
    {
        const int systemCommand = 0x0112, minimize = 0xF020, displayChanged = 0x007E, hitTest = 0x0084, hitCaption = 2;
        if (m.Msg == hitTest)
        {
            long packed = m.LParam.ToInt64();
            var point = PointToClient(new Point(unchecked((short)packed), unchecked((short)(packed >> 16))));
            if (point.Y < Padding.Top && !_minimize.Bounds.Contains(point))
            {
                m.Result = hitCaption;
                return;
            }
        }
        if (m.Msg == systemCommand && ((int)m.WParam & 0xFFF0) == minimize)
        {
            MinimizeToTray();
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == displayChanged && Visible) PlaceWindow();
    }

    /// <summary>切换缩放比例时同时更新纸面四周的留白和圆角。</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (Visible) PlaceWindow(e.SuggestedRectangle);
    }

    /// <summary>随主窗显隐同步收回四角的透明图层。</summary>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _edges?.Place(Bounds, Visible);
    }

    /// <summary>拖动标题栏时，四角的透明图层跟随窗口平移。</summary>
    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        _edges?.Place(Bounds, Visible);
    }

    /// <summary>标题栏与按钮齐高，正文从深色标题栏下方开始。</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        BronzeWindowFrame.Paint(e.Graphics, ClientSize, DeviceDpi / 96f, false, Rectangle.Empty,
            Padding.Top, WindowCaption.Background, SettingsPlacement.WingPaperInset, SettingsPlacement.WingPaper);
        var title = Rectangle.FromLTRB(Padding.Left + LogicalToDeviceUnits(8), Padding.Left, _minimize.Left, Padding.Top);
        _caption.Paint(this, e.Graphics, title, _note);
    }

    /// <summary>助手生命周期结束后移除图标及圆角窗口。</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _attention?.Dispose();
            _attention = null;
            _hints.Dispose();
            _edges?.Dispose();
            _edges = null;
        }
        base.Dispose(disposing);
        if (disposing)
        {
            _caption.Dispose();
            _heading.Dispose();
            _body.Dispose();
            _note.Dispose();
            _symbols.Dispose();
        }
    }
}
