/*
 * 文件职责：在 RDP 画面获得焦点时读取物理鼠标的相对移动量。
 * 用当前可见画面限制光标，原始输入独立于光标位置，碰到边缘后仍可报告位移。
 * 按住 Alt 或离开预览时归还光标范围与原始输入注册。
 */
using System.ComponentModel;
using System.Runtime.InteropServices;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed class PreviewMouseCapture : IDisposable
{
    private nint _owner;
    private Device? _previous;
    private Rectangle _clip, _previousClip;
    private Point? _gameAnchor;

    /// <summary>在画面内原地开始捕获。每次同步都更新可见边界，窗口外的光标不会被拉回。</summary>
    internal bool Start(Form owner, Control preview, Point? lockPoint = null)
    {
        bool active = _owner != 0;
        Rectangle previous = active ? _previousClip : Cursor.Clip;
        Rectangle bounds = CaptureBounds(VisibleBounds(preview), previous, Cursor.Position, active, AltDown, lockPoint);
        if (bounds.IsEmpty)
        {
            Dispose();
            return false;
        }
        if (!active)
        {
            _previousClip = previous;
            _previous = MouseRegistration();
            SetDevice(new Device { Page = 1, Usage = 2, Target = owner.Handle });
            _owner = owner.Handle;
        }
        if (_clip != bounds)
        {
            // 扩大裁切范围时，Windows 可能重新使用上一次未裁切的坐标。只在离开锁点的这一刻对齐一次。
            bool releaseAtAnchor = _gameAnchor.HasValue && bounds.Contains(_gameAnchor.Value) &&
                !lockPoint.HasValue && Cursor.Clip == _clip;
            Cursor.Clip = bounds;
            if (releaseAtAnchor) Cursor.Position = _gameAnchor.GetValueOrDefault();
            _clip = bounds;
        }
        _gameAnchor = lockPoint.HasValue && bounds.Size == new Size(1, 1) ? lockPoint : null;
        return true;
    }

    /// <summary>计算本次应设置的范围。首次进入只接管画面内的指针，已捕获时允许边界随窗口调整。</summary>
    internal static Rectangle CaptureBounds(Rectangle visible, Rectangle previous, Point pointer, bool active, bool altDown,
        Point? lockPoint = null)
    {
        Rectangle bounds = Rectangle.Intersect(visible, previous);
        if (altDown || bounds.Width <= 0 || bounds.Height <= 0 || (!active && !bounds.Contains(pointer)))
            return Rectangle.Empty;
        // 游戏已锁住远端指针时，物理位移仍会到达 WM_INPUT，本地指针则停在相同的画面像素。
        if (lockPoint is Point anchor && bounds.Contains(anchor))
            return new Rectangle(anchor, new Size(1, 1));
        return bounds;
    }

    /// <summary>逐层裁切客户区，使 1:1 滚动视口、画面黑边、屏幕边界均不被计入捕获范围。</summary>
    internal static Rectangle VisibleBounds(Control preview)
    {
        Rectangle bounds = SystemInformation.VirtualScreen;
        for (Control? control = preview; control != null; control = control.Parent)
            bounds.Intersect(control.RectangleToScreen(control.ClientRectangle));
        return bounds;
    }

    /// <summary>从本机键盘读取 Alt 的按下状态，即使 RDP 输入线程持有键盘焦点也可临时释放。</summary>
    internal static bool AltDown => GetAsyncKeyState((int)Keys.Menu) < 0;

    /// <summary>从 WM_INPUT 取出物理位移。触屏、绝对定位设备及纯按钮通知留给系统处理。</summary>
    internal void Read(nint handle, ChildMouseRelay? relay)
    {
        if (_owner == 0 || relay == null) return;
        uint size = 48;
        if (GetRawInputData(handle, 0x10000003, out var mouse, ref size, 24) != 48 ||
            mouse.Type != 0 || (mouse.Flags & 1) != 0 || (mouse.X == 0 && mouse.Y == 0)) return;
        relay.Move(mouse.X, mouse.Y);
    }

    /// <summary>归还本次占用的鼠标与光标范围。其他组件已接管时不覆盖其注册。</summary>
    public void Dispose()
    {
        if (_owner == 0) return;
        try
        {
            if (Cursor.Clip == _clip)
                Cursor.Clip = _previousClip == SystemInformation.VirtualScreen ? Rectangle.Empty : _previousClip;
            if (MouseRegistration()?.Target == _owner)
                SetDevice(_previous ?? new Device { Page = 1, Usage = 2, Flags = 1 });
        }
        finally { _owner = 0; _clip = Rectangle.Empty; _gameAnchor = null; }
    }

    /// <summary>查找本进程已经注册的通用鼠标设备，不改变键盘或其他 HID 的目标窗口。</summary>
    private static Device? MouseRegistration()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<Device>();
        if (GetRegisteredRawInputDevices(null, ref count, size) == uint.MaxValue) throw new Win32Exception();
        if (count == 0) return null;
        Device[] devices = new Device[count];
        if (GetRegisteredRawInputDevices(devices, ref count, size) == uint.MaxValue) throw new Win32Exception();
        foreach (var device in devices) if (device.Page == 1 && device.Usage == 2) return device;
        return null;
    }

    /// <summary>安装或还原单个 HID 注册，拒绝静默忽略内核错误。</summary>
    private static void SetDevice(Device device)
    {
        if (!RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<Device>())) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Device { internal ushort Page, Usage; internal uint Flags; internal nint Target; }
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct MouseData
    {
        [FieldOffset(0)] internal uint Type;
        [FieldOffset(24)] internal ushort Flags;
        [FieldOffset(36)] internal int X;
        [FieldOffset(40)] internal int Y;
    }

    /// <summary>查询当前进程 RAWINPUTDEVICE 列表。</summary>
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetRegisteredRawInputDevices([Out] Device[]? devices, ref uint count, uint size);
    /// <summary>设置本进程的原始输入路由。</summary>
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    /// <summary>读取一个原始鼠标包，使用本项目支持的 Windows x64 布局。</summary>
    [DllImport("user32.dll")] private static extern uint GetRawInputData(nint input, uint command, out MouseData data, ref uint size, uint header);
    /// <summary>读取虚拟键当前的物理状态，高位为一表示按住。</summary>
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
