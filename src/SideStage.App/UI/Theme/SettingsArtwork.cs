/*
 * 文件职责：从应用资源读取高级设置用到的图案，给标题栏和选项缩略图绘制同一款齿轮。
 * 回形针的金属丝和齿轮分开绘制，旋转时只有上端的齿轮会动。每个主窗口持有一份素材。
 */
using System.Drawing.Drawing2D;
using Svg;

namespace SideStage.App;

internal sealed class SettingsArtwork : IDisposable
{
    private readonly Bitmap _wheel = LoadImage("SettingsGear.png");
    private Bitmap? _wire;

    /// <summary>按项目文件里的资源名打开素材。打包后的应用也从程序集读取。</summary>
    private static Stream Open(string name) =>
        typeof(SettingsArtwork).Assembly.GetManifestResourceStream($"SideStage.App.{name}")
        ?? throw new InvalidDataException($"缺少设置页图片 {name}。");

    /// <summary>复制原图的透明像素，释放资源流后仍可按不同 DPI 采样。</summary>
    private static Bitmap LoadImage(string name)
    {
        using var stream = Open(name);
        using Bitmap source = new(stream);
        return new Bitmap(source);
    }

    /// <summary>把回形针按原稿的四倍大小栅格化，避免每帧重新解析金属丝的渐变和遮罩。</summary>
    private static Bitmap LoadWire()
    {
        using var stream = Open("Paperclip.svg");
        return SvgDocument.Open<SvgDocument>(stream).Draw(328, 324);
    }

    /// <summary>在给定画布中绘制装饰，纸夹的窗框交界在原稿第 37 行，齿轮轴心位于 (60,19)。</summary>
    internal void Paint(Graphics g, RectangleF area, SettingsEntryStyle style, float angle, bool hover = false)
    {
        GraphicsState state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        bool clip = style == SettingsEntryStyle.Paperclip;
        g.TranslateTransform(area.X, area.Y);
        g.ScaleTransform(area.Width / (clip ? 82 : 62), area.Height / (clip ? 81 : 62));
        if (clip) g.DrawImage(_wire ??= LoadWire(), 0, 0, 82, 81);
        g.TranslateTransform(clip ? 60 : 31, clip ? 19 : 31);
        g.RotateTransform(angle % 360);
        float radius = (clip ? 17 : 25) * (hover ? 1.06f : 1);
        g.DrawImage(_wheel, -radius, -radius, 2 * radius, 2 * radius);
        g.Restore(state);
    }

    /// <summary>关闭主窗口时释放原图和已经生成的回形针。</summary>
    public void Dispose()
    {
        _wire?.Dispose();
        _wheel.Dispose();
    }
}
