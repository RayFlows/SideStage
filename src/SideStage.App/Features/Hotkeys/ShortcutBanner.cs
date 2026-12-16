/*
 * 文件职责：在主窗内容区顶部展示一条快捷键反馈。观看模式和游戏鼠标共用窗口、计时器和图案缓存。
 * 动画约定：内容变化时原位替换，从最后一次操作开始停留两秒。收回途中再次触发则沿原路径折返。
 * 绘制约定：分层子窗口由工作区裁切，移动只更新坐标。鼠标穿透且窗口始终保留原键盘焦点。
 */
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace SideStage.App;

internal enum ShortcutIcon { Watch, Control, Mouse, MouseOff, Warning }

/// <summary>用单调时钟计算下拉位置。独立于窗口消息的到达频率，允许在任意一帧折返。</summary>
internal sealed class BannerMotion
{
    private const int EnterMs = 220, LeaveMs = 165, HoldMs = 2000;
    private double _start;
    private long _from, _until;

    /// <summary>延长当前停留时间。滑入期间的连续按键保持原来的动画轨迹。</summary>
    internal void Restart(long now)
    {
        if (now >= _until)
        {
            _start = Progress(now);
            _from = now;
        }
        _until = Math.Max(now, _from + (long)Math.Ceiling((1 - _start) * EnterMs)) + HoldMs;
    }

    /// <summary>从隐藏到完全展开返回 0 到 1 之间的位置，退出时反向移动。</summary>
    internal double Progress(long now)
    {
        if (_until == 0) return 0;
        if (now >= _until) return 1 - Math.Pow(Math.Min(1d, (now - _until) / (double)LeaveMs), 2);
        double t = Math.Min(1, (now - _from) / Math.Max(1, EnterMs * (1 - _start)));
        return 1 - (1 - _start) * Math.Pow(1 - t, 3);
    }

    /// <summary>跳过中间没有任何位移的停留帧。</summary>
    internal int NextTick(long now) => Progress(now) >= 1 && now < _until ? (int)(_until - now) : 15;

    /// <summary>断开或切换页面后立即结束本次反馈。</summary>
    internal void Clear() => _until = 0;
}

internal sealed class ShortcutBanner : NativeWindow, IDisposable
{
    private readonly Control _host;
    private readonly BannerMotion _motion = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Dictionary<(string, ShortcutIcon), Bitmap> _faces = [];
    private (string Text, ShortcutIcon Icon)? _current;
    private int _dpi;
    internal bool Active => _timer.Enabled;
    internal int FaceCount => _faces.Count;

    /// <summary>创建不激活的透明子窗口，使用宿主的工作区作为滑入和裁切边界。</summary>
    internal ShortcutBanner(Control host)
    {
        _host = host;
        CreateHandle(new CreateParams { Parent = host.Handle, Style = 0x40000000, ExStyle = 0x80000 | 0x20 | 0x08000000,
            Width = host.LogicalToDeviceUnits(240), Height = host.LogicalToDeviceUnits(64) });
        _timer.Tick += Tick;
        host.SizeChanged += Reposition;
        host.DpiChangedAfterParent += Reposition;
    }

    /// <summary>连续收到同一结果时只续期。不同结果共用原位置，不重新创建窗口。</summary>
    internal void ShowResult(string text, ShortcutIcon icon)
    {
        long now = Environment.TickCount64;
        _motion.Restart(now);
        if (_current != (text, icon) || _dpi != _host.DeviceDpi)
        {
            _current = (text, icon);
            Upload();
        }
        _timer.Stop();
        Move(now);
        _timer.Start();
    }

    /// <summary>仅在跨屏或内容变化时提交图案。首次绘制后缓存同一 DPI 下的有限种反馈。</summary>
    private void Upload()
    {
        if (_current is not { } key) return;
        if (_dpi != _host.DeviceDpi)
        {
            ClearFaces();
            _dpi = _host.DeviceDpi;
        }
        if (!_faces.TryGetValue(key, out var face)) _faces[key] = face = Draw(key.Text, key.Icon, _dpi);
        BronzeCornerEdges.CornerWindow.Upload(Handle, face);
    }

    /// <summary>位置变化由原生窗口完成。没有位移的两秒停留期只设置一次唤醒。</summary>
    private void Move(long now)
    {
        if (_current is not { } key) return;
        var size = _faces[key].Size;
        int x = (_host.ClientSize.Width - size.Width) / 2;
        int y = (int)Math.Round((size.Height + _host.LogicalToDeviceUnits(5)) * _motion.Progress(now)) - size.Height;
        SetWindowPos(Handle, 0, x, y, 0, 0, 0x51); // 显示在原生画面上方，保持尺寸且不激活。
        _timer.Interval = _motion.NextTick(now);
    }

    /// <summary>计时到期时滑回顶部，并在完全离开可见区域后停表。</summary>
    private void Tick(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        if (_motion.Progress(now) <= 0) Dismiss();
        else Move(now);
    }

    /// <summary>窗口缩放时随内容区居中，切换显示器时重新采样图案。</summary>
    private void Reposition(object? sender, EventArgs e)
    {
        if (!_timer.Enabled || Handle == 0) return;
        if (_host.DeviceDpi != _dpi) Upload();
        Move(Environment.TickCount64);
    }

    /// <summary>移除当前反馈，保留已生成的图案供下一次使用。</summary>
    internal void Dismiss()
    {
        _timer.Stop();
        _motion.Clear();
        if (Handle != 0) SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x97);
    }

    /// <summary>使用应用字体和系统图标绘制纸色提示。所有组合共用固定宽度，切换时左右边缘保持原位。</summary>
    internal static Bitmap Draw(string text, ShortcutIcon icon, int dpi)
    {
        float scale = dpi / 96f;
        var bitmap = new Bitmap((int)Math.Round(240 * scale), (int)Math.Round(64 * scale), PixelFormat.Format32bppPArgb);
        bitmap.SetResolution(96, 96);
        using var g = Graphics.FromImage(bitmap);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var path = new GraphicsPath();
        path.AddArc(10, 7, 44, 44, 90, 180);
        path.AddArc(186, 7, 44, 44, 270, 180);
        path.CloseFigure();
        using var shadow = new SolidBrush(Color.FromArgb(32, 42, 33, 26));
        g.TranslateTransform(0, 2);
        g.FillPath(shadow, path);
        g.TranslateTransform(0, -2);
        using var paper = new SolidBrush(Color.FromArgb(255, 247, 231));
        using var ink = new SolidBrush(Color.FromArgb(76, 54, 36));
        using var brass = new SolidBrush(Color.FromArgb(147, 97, 38));
        g.FillPath(paper, path);
        using var font = TheatreTypography.Create(10.5f, FontStyle.Bold);
        using var symbols = new Font("Segoe MDL2 Assets", 13);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        string glyph = icon switch
        {
            ShortcutIcon.Watch => "\uE7B3", ShortcutIcon.Control => "\uE8B0",
            ShortcutIcon.Warning => "\uE7BA", _ => "\uE962"
        };
        float width = g.MeasureString(text, font).Width;
        float x = 120 - (width + 27) / 2;
        g.DrawString(glyph, symbols, brass, new PointF(x + 10, 29), center);
        if (icon == ShortcutIcon.MouseOff)
        {
            using var slash = new Pen(brass.Color, 1.6f);
            g.DrawLine(slash, x + 2, 21, x + 18, 37);
        }
        g.DrawString(text, font, ink, new PointF(x + 27 + width / 2, 29), center);
        return bitmap;
    }

    /// <summary>归还上一块显示器对应的图案缓存。</summary>
    private void ClearFaces()
    {
        foreach (var bitmap in _faces.Values) bitmap.Dispose();
        _faces.Clear();
    }

    /// <summary>解除所有窗口事件，归还计时器、图案和分层窗口。</summary>
    public void Dispose()
    {
        _host.SizeChanged -= Reposition;
        _host.DpiChangedAfterParent -= Reposition;
        _timer.Dispose();
        ClearFaces();
        if (Handle != 0) DestroyHandle();
    }

    /// <summary>移动、显示或收回原生提示，不更改前台焦点。</summary>
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
