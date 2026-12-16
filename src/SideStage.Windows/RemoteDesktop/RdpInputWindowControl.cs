/*
 * 文件职责：定位并禁用/恢复 RDP ActiveX 内部负责接收键鼠的原生窗口。
 * 该窗口标题固定为 "Input Capture Window"，只禁用它的输入，不重建连接、不断开预览，画面继续由 RDP 控件渲染。
 * 安全约束：每次切换都读回真实状态；找不到窗口或状态未确认时一律报告失败，由宿主按「未隔离」处理。
 */
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace SideStage.Windows.RemoteDesktop;

/// <summary>输入阻断的施加结果。找不到窗口与施加失败需要宿主区别对待。</summary>
internal enum RdpInputBlockResult
{
    /// <summary>已读回目标状态。</summary>
    Applied,

    /// <summary>RDP 尚未创建输入窗口（例如仍在登录画面），只能记录期望状态。</summary>
    WindowMissing,

    /// <summary>找到窗口，但未能读回目标状态。</summary>
    Failed,
}

/// <summary>
/// 管理 RDP 预览控件内部输入窗口的启用状态，并按宿主句柄缓存窗口位置。
/// </summary>
internal static class RdpInputWindowControl
{
    private const string InputWindowTitle = "Input Capture Window";
    private const int WindowTextCapacity = 256;

    // 每次新连接都会重建内部窗口，缓存以控件句柄为键并在句柄失效后自动丢弃。
    private static readonly ConcurrentDictionary<nint, nint> InputWindows = new();

    /// <summary>只认可当前连接已确认过的窗口。ActiveX 更换输入窗口后须由宿主重新应用拦截。</summary>
    internal static bool IsBlocked(nint host) =>
        InputWindows.TryGetValue(host, out var window) && IsChild(host, window) && !IsWindowEnabled(window);

    /// <summary>
    /// 禁用或恢复输入窗口，并读回真实状态。
    /// EnableWindow 的返回值表示「此前是否已禁用」，因此不能用来判断本次是否成功。
    /// </summary>
    internal static RdpInputBlockResult SetEnabled(nint rdpHostWindow, bool enabled)
    {
        nint inputWindow = FindInputWindow(rdpHostWindow);
        if (inputWindow == 0)
        {
            return RdpInputBlockResult.WindowMissing;
        }

        _ = EnableWindow(inputWindow, enabled);
        if (!IsWindow(inputWindow))
        {
            InputWindows.TryRemove(rdpHostWindow, out _);
            return RdpInputBlockResult.Failed;
        }

        return IsWindowEnabled(inputWindow) == enabled
            ? RdpInputBlockResult.Applied
            : RdpInputBlockResult.Failed;
    }

    /// <summary>
    /// 把键盘焦点交还输入窗口。被禁用期间系统已把焦点移走，仅重新启用窗口不会让 RDP 恢复输入转发。
    /// </summary>
    internal static bool TryFocusInputWindow(nint rdpHostWindow)
    {
        nint inputWindow = FindInputWindow(rdpHostWindow);
        if (inputWindow == 0)
        {
            return false;
        }

        _ = SetFocus(inputWindow);
        return GetFocus() == inputWindow;
    }

    /// <summary>丢弃某个宿主句柄的缓存；连接重建或控件销毁后必须调用。</summary>
    internal static void ClearCache(nint rdpHostWindow) =>
        InputWindows.TryRemove(rdpHostWindow, out _);

    /// <summary>先查缓存，失效时枚举当前宿主下的原生子窗口并按标题精确匹配。</summary>
    private static nint FindInputWindow(nint rdpHostWindow)
    {
        if (rdpHostWindow == 0)
        {
            return 0;
        }

        if (InputWindows.TryGetValue(rdpHostWindow, out nint cached))
        {
            if (IsWindow(cached) && IsChild(rdpHostWindow, cached))
            {
                return cached;
            }

            InputWindows.TryRemove(rdpHostWindow, out _);
        }

        nint inputWindow = 0;
        EnumChildWindowCallback callback = (window, _) =>
        {
            StringBuilder text = new(WindowTextCapacity);
            _ = GetWindowText(window, text, text.Capacity);
            if (!string.Equals(text.ToString(), InputWindowTitle, StringComparison.Ordinal))
            {
                return true;
            }

            inputWindow = window;
            return false;
        };

        _ = EnumChildWindows(rdpHostWindow, callback, 0);
        if (inputWindow != 0)
        {
            InputWindows[rdpHostWindow] = inputWindow;
        }

        return inputWindow;
    }

    private delegate bool EnumChildWindowCallback(nint window, nint parameter);

    /// <summary>枚举宿主及其下各层子窗口，直到回调返回 false。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumChildWindows(nint parentWindow, EnumChildWindowCallback callback, nint parameter);

    /// <summary>读取原生窗口标题，用于识别输入窗口。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int maximumLength);

    /// <summary>启停单个原生窗口的输入。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enabled);

    /// <summary>读取窗口当前的启用状态。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint window);

    /// <summary>确认窗口句柄仍然有效。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint window);

    /// <summary>核对父子关系，避免复用到已被回收重用的句柄。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(nint parentWindow, nint window);

    /// <summary>把键盘焦点交给指定窗口，返回此前的焦点窗口。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint window);

    /// <summary>读取当前线程的焦点窗口，用于确认焦点归还结果。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern nint GetFocus();
}
