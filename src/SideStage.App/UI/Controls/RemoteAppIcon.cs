/*
 * 文件职责：在远程设置分组旁显示本机应用图标。程序缺失或无法提取图标时显示对应的设备符号。
 * 读取范围：只读本机程序的图标资源，不启动应用。图标和设置页一起释放，跨屏时按当前 DPI 绘制。
 */
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using SideStage.StartupGate;

namespace SideStage.App;

/// <summary>与标题共用一行的装饰图标。应用名称由相邻的文字控件提供。</summary>
internal sealed class RemoteAppIcon : Control
{
    private readonly Bitmap? _image;
    private readonly string _symbol;

    /// <summary>从 Windows 系统目录读取远程桌面连接图标，精简系统可使用显示器符号。</summary>
    internal static RemoteAppIcon WindowsDesktop(Font font) =>
        new(font, "\uE7F4", () => Path.Combine(Environment.SystemDirectory, "mstsc.exe"));

    /// <summary>沿用本机 UU 服务的安装目录，客户端未安装时保留手机符号。</summary>
    internal static RemoteAppIcon Uu(Font font) => new(font, "\uE8EA", () =>
    {
        const string service = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\GameViewerService";
        if (Registry.GetValue(service, "ImagePath", null) is not string command ||
            !Dispatcher.TrySplit(command, out string path, out _) ||
            !Path.GetFileName(path).Equals("GameViewerService.exe", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.Combine(Path.GetDirectoryName(path)!, "bin", "GameViewer.exe");
    });

    /// <summary>从 Windows 已安装应用列表读取 ToDesk 的图标。</summary>
    internal static RemoteAppIcon ToDesk(Font font) =>
        new(font, "\uE8EA", () => InstalledIcon("ToDesk", "ToDesk.exe"));

    /// <summary>向日葵的客户端与服务可能使用不同的程序文件，选用客户端图标。</summary>
    internal static RemoteAppIcon Sunlogin(Font font) =>
        new(font, "\uE8EA", () => InstalledIcon("Oray AweSun RemoteClient", "AweSun.exe"));

    /// <summary>只从指定应用的安装记录提取本地程序路径，兼容带引号和图标索引的值。</summary>
    private static string? InstalledIcon(string app, string executable)
    {
        foreach (string view in new[] { @"SOFTWARE", @"SOFTWARE\WOW6432Node" })
        {
            string key = $@"HKEY_LOCAL_MACHINE\{view}\Microsoft\Windows\CurrentVersion\Uninstall\{app}";
            if (Registry.GetValue(key, "DisplayIcon", null) is not string value) continue;
            string path = value.Trim();
            if (path.EndsWith(",0", StringComparison.Ordinal)) path = path[..^2];
            path = path.Trim('"');
            if (Path.IsPathFullyQualified(path) && path[1] == ':' &&
                Path.GetFileName(path).Equals(executable, StringComparison.OrdinalIgnoreCase)) return path;
        }
        return null;
    }

    /// <summary>只在创建子页时提取一次图像，保留较大的原图供高分屏采样。</summary>
    private RemoteAppIcon(Font font, string symbol, Func<string?> locate)
    {
        Font = font;
        _symbol = symbol;
        TabStop = false;
        Anchor = AnchorStyles.Left;
        AccessibleRole = AccessibleRole.None;
        DrawerMetrics.Bind(this, () => Size = LogicalToDeviceUnits(new Size(20, 20)));
        DrawerMetrics.Margin(this, PaperFieldSurface.TextInset, 0, 7, 0);
        try
        {
            if (locate() is not { } path || !File.Exists(path)) return;
            using var original = Icon.ExtractIcon(path, 0, 48);
            _image = original?.ToBitmap();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException
            or SecurityException or ExternalException or OutOfMemoryException)
        {
            // 图标缺失时仍可编辑开关，恢复功能会独立核验实际运行的应用。
        }
    }

    /// <summary>以相同的尺寸居中绘制本机图标或纸面配色的后备符号。</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        if (_image == null)
        {
            TextRenderer.DrawText(e.Graphics, _symbol, Font, ClientRectangle, PaperFieldSurface.Brass,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return;
        }
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(_image, ClientRectangle);
    }

    /// <summary>返回总览时释放当前分组持有的图像。</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _image?.Dispose();
        base.Dispose(disposing);
    }
}
