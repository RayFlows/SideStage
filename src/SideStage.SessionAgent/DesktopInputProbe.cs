/*
 * 文件名称：DesktopInputProbe.cs
 * 文件职责：在已核验的子会话内，向普通交互桌面投递游戏鼠标位移或零位移探针。
 * 输入边界：每次投递前检查当前输入桌面，只发送移动事件。
 */
using System.Runtime.InteropServices;
using System.Text;
using SideStage.Core.Processes;

namespace SideStage.SessionAgent;

internal static class DesktopInputProbe
{
    /// <summary>
    /// 核对窗口站、代理线程桌面和当前输入桌面，再检查 Windows 实际接纳的事件数。
    /// 访问不到输入桌面或事件数为零，均表示本次未通过。
    /// </summary>
    internal static bool TryZeroMove() => TryMove(0, 0);

    /// <summary>查询子会话实际显示的系统指针。状态未知或触摸抑制时保留 RDP 原有定位。</summary>
    internal static bool IsCursorHidden()
    {
        CursorInfo info = new() { Size = Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && info.Flags == 0;
    }

    /// <summary>只镜像隐藏指针的真实单点限制。自由指针、局限于窗口的指针以及未知状态均沿用正常定位。</summary>
    internal static SessionCursorLock ReadLock()
    {
        if (!IsCursorHidden() || !GetClipCursor(out var clip) ||
            clip.Right - (long)clip.Left is < 0 or > 1 || clip.Bottom - (long)clip.Top is < 0 or > 1)
            return default;
        Rectangle desktop = SystemInformation.VirtualScreen;
        if (!desktop.Contains(clip.Left, clip.Top)) return default;
        return new SessionCursorLock(clip.Left - desktop.Left, clip.Top - desktop.Top, desktop.Width, desktop.Height);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenRect { internal int Left, Top, Right, Bottom; }
    /// <summary>读取子会话内的光标限制边界，保留游戏设置的零宽单点矩形。</summary>
    [DllImport("user32.dll")] private static extern bool GetClipCursor(out ScreenRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { internal int Size, Flags; internal nint Cursor; internal System.Drawing.Point Position; }

    /// <summary>读取本输入桌面上的系统光标状态。</summary>
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);

    /// <summary>只在普通交互桌面提交一个相对移动事件，返回 Windows 是否实际接收。</summary>
    internal static bool TryMove(int dx, int dy)
    {
        nint desktop = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS
        if (desktop == 0) return false;
        try
        {
            if (!IsNamed(GetProcessWindowStation(), "WinSta0") ||
                !IsNamed(GetThreadDesktop(GetCurrentThreadId()), "Default") || !IsNamed(desktop, "Default"))
                return false;

            MouseInputEvent input = new() { X = dx, Y = dy, Flags = 1 }; // MOUSEEVENTF_MOVE
            return SendInput(1, ref input, Marshal.SizeOf<MouseInputEvent>()) == 1;
        }
        finally { CloseDesktop(desktop); }
    }

    /// <summary>读取内核对象名称。查询失败时拒绝向未知桌面发送输入。</summary>
    private static bool IsNamed(nint handle, string expected)
    {
        StringBuilder name = new(256);
        return handle != 0 && GetUserObjectInformationW(handle, 2, name, name.Capacity * sizeof(char), out _)
            && string.Equals(name.ToString(), expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>本项目仅支持 x64。INPUT 的鼠标联合体从第 8 字节开始，dwFlags 位于第 20 字节。</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct MouseInputEvent
    {
        [FieldOffset(8)] internal int X;
        [FieldOffset(12)] internal int Y;
        [FieldOffset(20)] internal uint Flags;
    }

    /// <summary>打开当前接收输入的桌面，只申请读取对象名称的权限。</summary>
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    /// <summary>归还输入桌面句柄。</summary>
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    /// <summary>取得代理进程绑定的窗口站。</summary>
    [DllImport("user32.dll")] private static extern nint GetProcessWindowStation();
    /// <summary>取得调用线程编号。</summary>
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    /// <summary>取得指定线程当前绑定的桌面。</summary>
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    /// <summary>查询窗口站或桌面的 Unicode 名称。</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetUserObjectInformationW(nint handle, int index, StringBuilder name, int length, out int needed);
    /// <summary>投递一个鼠标事件，返回 Windows 实际接纳的事件数。</summary>
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref MouseInputEvent input, int size);
}
