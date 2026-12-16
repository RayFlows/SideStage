/*
 * 文件职责：将三种设置入口并排显示在同一组单选按钮中，保留方向键切换和系统读屏状态。
 * 选择框按实际字号留出文字高度，图案与勾选标记单独占一行。
 */
using System.Drawing.Drawing2D;

namespace SideStage.App;

internal sealed class SettingsStyleOption : RadioButton
{
    private readonly SettingsArtwork _artwork;
    private readonly Font _symbols;
    internal SettingsEntryStyle Style { get; }

    /// <summary>初始化一个整格可点的选项，只有选中时才向主窗口提交样式。</summary>
    internal SettingsStyleOption(SettingsEntryStyle style, SettingsArtwork artwork, Font text, Font symbols,
        bool selected, Action<SettingsEntryStyle> choose)
    {
        _artwork = artwork;
        _symbols = symbols;
        Style = style;
        Text = style switch
        {
            SettingsEntryStyle.Brass => "黄铜齿轮",
            SettingsEntryStyle.Paperclip => "回形针",
            _ => "通用图标",
        };
        Font = text;
        Cursor = Cursors.Hand;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Checked = selected;
        CheckedChanged += (_, _) => { if (Checked) choose(Style); };
        MouseEnter += (_, _) => Invalidate();
        MouseLeave += (_, _) => Invalidate();
        DrawerMetrics.Bind(this, () => MinimumSize = new Size(0, DrawerMetrics.RowHeight(this, 70, 52)));
    }

    /// <summary>按同一个轴心居中图案和名称。勾选标记只占右上角，切换时文字位置保持不变。</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(PaperFieldSurface.Paper);
        bool hover = ClientRectangle.Contains(PointToClient(MousePosition));
        if (Checked || hover)
        {
            using SolidBrush fill = new(Checked ? Color.FromArgb(239, 219, 183) : PaperFieldSurface.Hover);
            using var path = BronzeWindowFrame.Outline(ClientRectangle, LogicalToDeviceUnits(6));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(fill, path);
        }
        int side = LogicalToDeviceUnits(34);
        Rectangle icon = new((Width - side) / 2, LogicalToDeviceUnits(6), side, side);
        const TextFormatFlags centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        if (Style == SettingsEntryStyle.Standard)
            TextRenderer.DrawText(g, "\uE713", _symbols, icon, PaperFieldSurface.Ink, centered);
        else _artwork.Paint(g, icon, Style, 0);
        if (Checked)
        {
            int left = Width - LogicalToDeviceUnits(18);
            using Pen tick = new(PaperFieldSurface.Brass, Math.Max(1, DeviceDpi / 80f));
            g.DrawLines(tick, new Point[] { new(left, LogicalToDeviceUnits(12)),
                new(left + LogicalToDeviceUnits(3), LogicalToDeviceUnits(15)),
                new(left + LogicalToDeviceUnits(9), LogicalToDeviceUnits(9)) });
        }
        TextRenderer.DrawText(g, Text, Font, Rectangle.FromLTRB(0, icon.Bottom, Width, Height - LogicalToDeviceUnits(3)),
            PaperFieldSurface.Ink, centered);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
    }
}
