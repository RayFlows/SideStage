/*
 * 文件职责：在原来的预览区域显示自动重连进度和取消入口。背景完全遮住旧画面，保留原生预览句柄。
 * 绘制约定：只在可见期间重绘中间的齿轮，切换步骤时复用同一组控件。
 */
namespace Sidetto.App;

internal sealed class ReconnectSurface : Panel
{
    private readonly Label _title, _detail;
    private readonly PaperCommandButton _cancel;
    private readonly ReconnectGear _gear = new();
    private readonly System.Windows.Forms.Timer _motion = new() { Interval = 30 };
    private Rectangle _wheel;
    private long _started;

    /// <summary>借用主窗口的字体，取消操作由持有连接的窗口处理。</summary>
    internal ReconnectSurface(Font title, Font body, EventHandler cancel)
    {
        Visible = false;
        Dock = DockStyle.Fill;
        DoubleBuffered = ResizeRedraw = true;
        BackColor = Color.FromArgb(31, 33, 34);
        AccessibleRole = AccessibleRole.StatusBar;
        _title = new Label { Font = title, ForeColor = Color.FromArgb(252, 240, 212), TextAlign = ContentAlignment.MiddleCenter };
        _detail = new Label { Font = body, ForeColor = Color.FromArgb(218, 208, 192), TextAlign = ContentAlignment.MiddleCenter };
        _cancel = new PaperCommandButton
        {
            Text = "取消重连", Font = body, ForeColor = _title.ForeColor, FaceColor = Color.FromArgb(77, 67, 56),
            AccessibleDescription = "断开连接，保留子会话和其中的程序。",
        };
        _cancel.Click += cancel;
        Controls.AddRange([_title, _detail, _cancel]);
        _motion.Tick += (_, _) => { if (_wheel.Width > 0) Invalidate(_wheel); };
        VisibleChanged += (_, _) =>
        {
            if (Visible) _started = Environment.TickCount64;
            _motion.Enabled = Visible && SystemInformation.IsMenuAnimationEnabled;
        };
        Paint += (_, e) =>
        {
            if (_wheel.Width > 0 && _wheel.IntersectsWith(e.ClipRectangle))
                _gear.Paint(e.Graphics, _wheel, _motion.Enabled ? Environment.TickCount64 - _started : 0);
        };
    }

    /// <summary>同一阶段只显示一次，避免轮询时把已经打开的设置侧栏盖住。</summary>
    internal void Present(string status, string detail)
    {
        if (_title.Text != status || _detail.Text != detail)
        {
            _title.Text = status;
            _detail.Text = detail;
            AccessibleName = status;
            PerformLayout();
        }
        if (Visible) return;
        BringToFront();
        Visible = true;
        Update();
    }

    /// <summary>按实际字号居中排放整组内容，在较矮的工作区优先保留文字和取消按钮。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_cancel == null || ClientSize.IsEmpty) return;
        int gap = LogicalToDeviceUnits(10);
        int available = DisplayRectangle.Width;
        int width = Math.Max(1, available - 4 * gap);
        int title = _title.GetPreferredSize(new Size(width, 0)).Height;
        int detail = _detail.GetPreferredSize(new Size(width, 0)).Height;
        Size button = TextRenderer.MeasureText(_cancel.Text, _cancel.Font) + LogicalToDeviceUnits(new Size(46, 18));
        int content = title + gap + detail + 3 * gap + button.Height;
        int size = Math.Clamp(ClientSize.Height - content - 4 * gap, 0, LogicalToDeviceUnits(80));
        int y = (ClientSize.Height - content - size - gap) / 2;
        var wheel = new Rectangle((available - size) / 2, y, size, size);
        if (_wheel != wheel)
        {
            Invalidate(Rectangle.Union(_wheel, wheel));
            _wheel = wheel;
        }
        _title.SetBounds(2 * gap, _wheel.Bottom + gap, width, title);
        _detail.SetBounds(2 * gap, _title.Bottom + gap, width, detail);
        _cancel.SetBounds((available - button.Width) / 2, _detail.Bottom + 3 * gap, button.Width, button.Height);
    }

    /// <summary>重连时直接关窗也停止动画。</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _motion.Dispose();
            _gear.Dispose();
        }
        base.Dispose(disposing);
    }
}
