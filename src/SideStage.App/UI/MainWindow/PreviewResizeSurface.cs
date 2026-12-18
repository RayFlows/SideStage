/*
 * 文件名称：PreviewResizeSurface.cs
 * 文件职责：连续改变大小时，主窗、外展设置页、铰链和齿轮共用一幅拖动画面。
 * 像素来源：只请求应用自己的窗口绘制，临时位图由本次拖动独占，释放后回到原生 RDP 输入。
 */
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SideStage.App;

internal sealed class PreviewResizeSurface : NativeWindow, IDisposable
{
    private ResizeFrameBuffer? _image, _page;
    private SettingsGear? _gear;
    private bool _visible;

    /// <summary>创建依附宿主、鼠标穿透且无法取得焦点的显示层。位置、尺寸和像素由同一次原生调用提交。</summary>
    internal PreviewResizeSurface(Form host)
    {
        CreateHandle(new CreateParams { Parent = host.Handle, Style = unchecked((int)0x80000000),
            ExStyle = 0x80000 | 0x20 | 0x08000000 | 0x80 });
    }

    /// <summary>读取宿主当前尺寸对应的客户区，补齐不透明像素和外圆弧后交给桌面合成器。</summary>
    internal void Present(Form host, SettingsGear? gear, SettingsWing? wing)
    {
        Point position = host.PointToScreen(Point.Empty), source = Point.Empty;
        Rectangle frame = new(position, host.ClientSize);
        if (wing?.Visible != true) wing = null;
        if (wing != null) frame = Rectangle.Union(frame, wing.Bounds);
        Size size = frame.Size;
        int radius = host.LogicalToDeviceUnits(BronzeWindowFrame.CornerRadius);
        var image = Capture(ref _image, host, size, radius, fullContent: true);
        if (wing != null)
        {
            var page = Capture(ref _page, wing, wing.ClientSize, radius, fullContent: false);
            image.IncludeWing(page, wing, host.ClientSize.Width, wing.Left - frame.Left);
        }
        _gear = gear;
        nint dc = image.IncludeEntry(gear, frame, ref position, ref size);
        uint blend = 0x01ff0000;
        if (!UpdateLayeredWindow(Handle, 0, ref position, ref size, dc, ref source, 0, ref blend, 2))
            throw new Win32Exception();
        bool includesEntry = dc != image.Dc;
        if (!_visible)
        {
            ShowWindow(Handle, 4);
            _visible = true;
            // 首帧仍在原位。等桌面显示合成后的齿轮，再撤下独立图层，避免两帧之间露出空白标题栏。
            if (includesEntry || wing != null) DwmFlush();
        }
        gear?.UseResizeFrame(includesEntry);
    }

    /// <summary>按拖动过程中最大的尺寸扩容，两扇窗各自保留原来的圆角。</summary>
    private static ResizeFrameBuffer Capture(ref ResizeFrameBuffer? buffer, Form window, Size required, int radius, bool fullContent)
    {
        if (buffer == null || buffer.Size.Width < required.Width || buffer.Size.Height < required.Height)
        {
            var capacity = new Size(Math.Max(required.Width + 96, buffer?.Size.Width ?? 0),
                Math.Max(required.Height + 96, buffer?.Size.Height ?? 0));
            var replacement = new ResizeFrameBuffer(capacity);
            buffer?.Dispose();
            buffer = replacement;
        }
        // 主窗保留 RDP 使用的完整内容。快速扩宽时铜边或标题按钮偶尔还没画完，按新尺寸补绘客户区。
        const uint clientOnly = 1, renderFullContent = 2;
        bool complete = fullContent && PrintWindow(window.Handle, buffer.Dc, clientOnly | renderFullContent)
            && buffer.HasPaintedFrame(window);
        if (!complete && !PrintWindow(window.Handle, buffer.Dc, clientOnly)) throw new Win32Exception();
        buffer.ApplyCornerAlpha(radius, window.ClientSize);
        return buffer;
    }

    /// <summary>清除本次拖动使用的合成窗口与内存图。</summary>
    public void Dispose()
    {
        _gear?.UseResizeFrame(false);
        if (Handle != 0) DestroyHandle();
        _page?.Dispose();
        _image?.Dispose();
    }

    /// <summary>请求目标窗口将自己及子窗口绘制到内存设备上下文。</summary>
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    /// <summary>在同一次合成提交中设置画面、大小和屏幕位置。</summary>
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(nint window, nint dc,
        ref Point position, ref Size size, nint sourceDc, ref Point source, uint key, ref uint blend, uint flags);
    /// <summary>显示合成层并保留宿主输入焦点。</summary>
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    /// <summary>等待桌面合成器完成首帧，连续调整尺寸时无需逐帧等待。</summary>
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
