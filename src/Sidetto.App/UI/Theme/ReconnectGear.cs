/*
 * 文件职责：绘制重连时的进度齿轮。轮齿和外圈共用一个轴心，中央的四角星保持不动。
 */
using System.Drawing.Drawing2D;

namespace Sidetto.App;

internal sealed class ReconnectGear : IDisposable
{
    private readonly GraphicsPath _gear = CreateGear();
    private readonly SolidBrush _ivory = new(Color.FromArgb(248, 230, 194));
    private readonly SolidBrush _gold = new(Color.FromArgb(233, 189, 119));
    private readonly Pen _rim = new(Color.FromArgb(179, 146, 95), 1.2f);

    /// <summary>把一段齿根圆弧和一个倒角齿重复八次。内孔通过路径的奇偶填充规则留空。</summary>
    private static GraphicsPath CreateGear()
    {
        var path = new GraphicsPath();
        using var step = new Matrix();
        step.Rotate(-45);
        PointF[] tooth = [new(23, -5), new(28, -4), new(29, -3), new(29, 3), new(28, 4), new(23, 5)];
        for (int i = 0; i < 8; i++)
        {
            if (i > 0) path.Transform(step);
            path.AddArc(-22, -22, 44, 44, -31, 17);
            path.AddLines(tooth);
        }
        path.CloseFigure();
        path.AddEllipse(-15, -15, 30, 30);
        return path;
    }

    /// <summary>按经过的时间计算角度。齿轮转一圈时，外圈两枚对称的菱形正好交换位置。</summary>
    internal void Paint(Graphics g, Rectangle area, long milliseconds)
    {
        float angle = milliseconds % 4800 * (360f / 4800);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TranslateTransform(area.X + area.Width / 2f, area.Y + area.Height / 2f);
        g.ScaleTransform(area.Width / 80f, area.Height / 80f);
        g.FillPolygon(_gold, [new Point(0, -11), new(3, -3), new(10, 0), new(3, 3),
            new(0, 11), new(-3, 3), new(-10, 0), new(-3, -3)]);
        g.RotateTransform(angle);
        g.FillPath(_ivory, _gear);
        g.RotateTransform(-1.5f * angle);
        for (int i = 0; i < 2; i++)
        {
            g.DrawArc(_rim, -35, -35, 70, 70, 10, 160);
            g.FillPolygon(_gold, [new Point(32, 0), new(35, -4), new(38, 0), new(35, 4)]);
            g.RotateTransform(180);
        }
        g.Restore(state);
    }

    /// <summary>窗口关闭时一并释放复用的绘图资源。</summary>
    public void Dispose()
    {
        _gear.Dispose();
        _ivory.Dispose();
        _gold.Dispose();
        _rim.Dispose();
    }
}
