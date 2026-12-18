/*
 * 文件职责：在本机控制台读取主屏的实际像素、方向和刷新率，按设备名称临时恢复显示模式。
 * 设备边界：核对适配器名称和活动显示器的设备接口路径，跳过复制屏幕、未接入控制台和身份不明的情况。
 * 写入范围：只设置原主屏的宽、高和刷新率，保留屏幕排列和 Windows 已保存的默认模式。
 */
using System.Runtime.InteropServices;
using SideStage.Core.Sessions;

namespace SideStage.App;

/// <summary>同一显示器在切换输出或旋转后，也需要重新确认适用的显示模式。</summary>
internal sealed record PrimaryDisplayMode(string Device, string Monitor, Size Pixels, int Refresh, int Orientation)
{
    /// <summary>核对原来的 Windows 输出、显示器和方向，避免设备名称被新接入的屏幕复用。</summary>
    internal bool SameScreen(PrimaryDisplayMode other) =>
        Device == other.Device && Monitor == other.Monitor && Orientation == other.Orientation;
}

/// <summary>将真实显示设置与恢复流程分开，流程测试可在内存里模拟屏幕变化。</summary>
internal interface IPrimaryDisplay
{
    /// <summary>返回指定本机控制台的主屏模式，无法确定时返回空值。</summary>
    PrimaryDisplayMode? Read(SessionId parent);

    /// <summary>当前模式仍然与刚才观察到的一致时，尝试还原原来的分辨率和刷新率。</summary>
    bool Restore(SessionId parent, PrimaryDisplayMode current, PrimaryDisplayMode original);
}

/// <summary>通过 GDI 的显示设备名操作单个屏幕，尺寸使用物理像素。</summary>
internal sealed class WindowsPrimaryDisplay : IPrimaryDisplay
{
    private const uint Attached = 1, Primary = 4, MirroringDriver = 8, InterfaceName = 1;
    private const int CurrentSettings = -1, TestMode = 2;
    private const int WidthField = 0x80000, HeightField = 0x100000, RefreshField = 0x400000;

    /// <summary>只在原父会话仍是本机控制台时枚举主屏，读取设备时跳过未连接的历史记录。</summary>
    public PrimaryDisplayMode? Read(SessionId parent)
    {
        if (parent.Value == 0 || WTSGetActiveConsoleSessionId() != parent.Value) return null;
        var adapter = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref adapter, 0); i++)
        {
            if ((adapter.Flags & (Attached | Primary | MirroringDriver)) != (Attached | Primary)) continue;
            var monitor = new DisplayDevice { Size = adapter.Size };
            string? id = null;
            for (uint j = 0; EnumDisplayDevicesW(adapter.Name, j, ref monitor, InterfaceName); j++)
            {
                if ((monitor.Flags & Attached) == 0) continue;
                if (id != null || string.IsNullOrEmpty(monitor.Id)) return null;
                id = monitor.Id;
            }
            var mode = new DisplayMode { Size = (ushort)Marshal.SizeOf<DisplayMode>() };
            if (id == null || !EnumDisplaySettingsW(adapter.Name, CurrentSettings, ref mode) ||
                mode.Width <= 0 || mode.Height <= 0 || mode.Refresh <= 1) return null;
            return new(adapter.Name, id, new(mode.Width, mode.Height), mode.Refresh, mode.Orientation);
        }
        return null;
    }

    /// <summary>先用 CDS_TEST 请驱动验证模式。检查结束后再次确认桌面未变，只向该设备提交一次临时切换。</summary>
    public bool Restore(SessionId parent, PrimaryDisplayMode current, PrimaryDisplayMode original)
    {
        if (!original.SameScreen(current) || original.Pixels == current.Pixels ||
            Read(parent) != current || !Supports(original) || Read(parent) != current) return false;
        var mode = RequestedMode(original);
        return ChangeDisplaySettingsExW(original.Device, ref mode, 0, 0, 0) == 0;
    }

    /// <summary>仅验证显示驱动能否接受目标模式，可单独运行这一步核对本机接口。</summary>
    internal static bool Supports(PrimaryDisplayMode original)
    {
        var mode = RequestedMode(original);
        return ChangeDisplaySettingsExW(original.Device, ref mode, 0, TestMode, 0) == 0;
    }

    /// <summary>仅标记待还原的三个字段，防止用未指定的位置或方向覆盖多屏布局。</summary>
    private static DisplayMode RequestedMode(PrimaryDisplayMode original) => new()
    {
        Size = (ushort)Marshal.SizeOf<DisplayMode>(),
        Fields = WidthField | HeightField | RefreshField,
        Width = original.Pixels.Width,
        Height = original.Pixels.Height,
        Refresh = original.Refresh
    };

    /// <summary>对应 DISPLAY_DEVICEW，枚举监视器时 Id 为设备接口路径。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Key;
    }

    /// <summary>DEVMODEW 的固定公开部分。按偏移读取显示字段，保留打印机共用的联合体和其余字段空间。</summary>
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode
    {
        [FieldOffset(68)] internal ushort Size;
        [FieldOffset(72)] internal int Fields;
        [FieldOffset(84)] internal int Orientation;
        [FieldOffset(172)] internal int Width;
        [FieldOffset(176)] internal int Height;
        [FieldOffset(184)] internal int Refresh;
    }

    /// <summary>查询当前连接本机控制台的会话编号。</summary>
    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    /// <summary>设备名为空时枚举适配器，传入适配器名称时枚举该输出连接的显示器。</summary>
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice info, uint flags);

    /// <summary>查询指定输出当前生效的显示模式。</summary>
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string device, int index, ref DisplayMode mode);

    /// <summary>只验证或临时应用指定输出的模式，返回零表示成功。</summary>
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string device, ref DisplayMode mode, nint window, int flags, nint parameter);
}
