/*
 * 文件职责：装配固定日志区的标题、说明入口和分隔线，随侧栏尺寸与 DPI 更新布局。
 * 绘制约定：底色和分隔线在同一缓冲区完成，原生窗口与拖动期间的整窗取图共用一份绘制逻辑。
 */
namespace SideStage.App;

/// <summary>日志区的固定标题行，左侧沿用设置页的小标题，右侧保留说明与目录入口。</summary>
internal sealed class ActivityLogHeading : TableLayoutPanel
{
    /// <summary>接收宿主提供的标题和说明按钮，不引用主窗口或读取日志目录。</summary>
    internal ActivityLogHeading(Label title, ActivityLogInfoButton info)
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        ColumnCount = 2;
        RowCount = 1;
        DrawerMetrics.Bind(this, () => MinimumSize = new Size(0, LogicalToDeviceUnits(35)));
        DrawerMetrics.Margin(title, PaperFieldSurface.TextInset, 6, 0, 6);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(title, 0, 0);
        Controls.Add(info, 1, 0);
    }

    /// <summary>分隔线与正文左右对齐，保留一个设备像素的线宽，缩到没有可用空间时不反向绘制。</summary>
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        int inset = LogicalToDeviceUnits(PaperFieldSurface.TextInset);
        int width = ClientSize.Width - 2 * inset;
        if (width <= 0) return;
        using SolidBrush rule = new(Color.FromArgb(203, 187, 162));
        e.Graphics.FillRectangle(rule, inset, 1, width, 1);
    }
}
