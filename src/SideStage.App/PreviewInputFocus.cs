/*
 * 文件职责：判断实际接收键盘的原生窗口是否属于当前 RDP 画面。
 * ActiveX 的输入窗口可能在独立线程上，必须查询前台线程而非 WinForms.ActiveControl。
 */
using System.Runtime.InteropServices;

namespace SideStage.App;

internal static class PreviewInputFocus
{
    /// <summary>核对前台宿主及其焦点子窗口，侧栏、其他程序和登录确认窗均不属于远程画面。</summary>
    internal static bool Inside(Form owner, Control preview)
    {
        if (!owner.IsHandleCreated || !preview.IsHandleCreated || GetForegroundWindow() != owner.Handle) return false;
        GuiThread info = new() { Size = Marshal.SizeOf<GuiThread>() };
        return GetGUIThreadInfo(0, ref info) && (info.Focus == preview.Handle || IsChild(preview.Handle, info.Focus));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread
    {
        internal int Size, Flags;
        internal nint Active, Focus, Capture, Menu, Move, Caret;
        internal Rectangle CaretBounds;
    }

    /// <summary>读取前台顶层窗口。</summary>
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    /// <summary>核对窗口实际父子关系。</summary>
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent, nint child);
    /// <summary>取得前台输入线程当前焦点窗口。</summary>
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
}
