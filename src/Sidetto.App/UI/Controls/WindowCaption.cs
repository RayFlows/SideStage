/*
 * 文件职责：主窗口和子会话助手共用标题栏图标、文字和窗口按钮。
 * 生命周期：每个窗口各自缓存当前 DPI 的图标和符号字体，随窗口一起释放。
 */
namespace Sidetto.App;

internal sealed class WindowCaption : IDisposable
{
    internal const int HeightDip = 30;
    internal const int ButtonWidthDip = 44;
    internal static readonly Color Background = Color.FromArgb(73, 55, 42);
    internal static readonly Color Foreground = Color.FromArgb(244, 238, 224);
    private readonly Font _symbols = new("Segoe MDL2 Assets", 9F);
    private Icon? _icon;

    /// <summary>使用系统窗口符号和中文辅助名称，保留鼠标悬停和按下反馈。</summary>
    internal PaperCommandButton CreateButton(string name, string glyph, EventHandler action)
    {
        CaptionButton button = new()
        {
            AccessibleName = name, Text = glyph, Font = _symbols,
            UseVisualStyleBackColor = false,
            FlatAppearance = { MouseOverBackColor = Color.FromArgb(101, 79, 60) },
            ForeColor = Foreground, BackColor = Background, FaceColor = Background, TabStop = false,
            Margin = Padding.Empty, Padding = Padding.Empty,
        };
        button.Click += action;
        return button;
    }

    /// <summary>标题栏按钮沿用内容区的键盘焦点，窗口还原时不会成为默认按钮。</summary>
    private sealed class CaptionButton : PaperCommandButton
    {
        /// <summary>托盘还原后，系统可能沿用上一次的鼠标跟踪，第一次移动也要能恢复悬停反馈。</summary>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHovered(ClientRectangle.Contains(e.Location));
        }

        /// <summary>仅在处理左键按下时跳过自动聚焦，松开和辅助技术调用仍走标准按钮流程。</summary>
        protected override void WndProc(ref Message message)
        {
            const int leftButtonDown = 0x0201, leftButtonDoubleClick = 0x0203;
            if (message.Msg is not (leftButtonDown or leftButtonDoubleClick))
            {
                base.WndProc(ref message);
                return;
            }

            bool selectable = GetStyle(ControlStyles.Selectable);
            SetStyle(ControlStyles.Selectable, false);
            try { base.WndProc(ref message); }
            finally { SetStyle(ControlStyles.Selectable, selectable); }
        }
    }

    /// <summary>在第一个窗口按钮之前绘制应用图标和标题。主窗口开启观看模式时为标记留出空间。</summary>
    internal void Paint(Form window, Graphics graphics, Rectangle title, Font font, Font? watchSymbols = null)
    {
        int iconSize = window.LogicalToDeviceUnits(24);
        if (window.Icon != null && title.Width >= iconSize)
        {
            if (_icon?.Width != iconSize)
            {
                _icon?.Dispose();
                _icon = new Icon(window.Icon, iconSize, iconSize);
            }
            graphics.DrawIcon(_icon, new Rectangle(title.Left, title.Top + (title.Height - iconSize) / 2, iconSize, iconSize));
            title = Rectangle.FromLTRB(title.Left + iconSize + window.LogicalToDeviceUnits(4), title.Top, title.Right, title.Bottom);
        }
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        if (watchSymbols != null)
        {
            const string label = "观看模式";
            const TextFormatFlags symbol = flags | TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter;
            // 先按原文测量。用零宽度和省略号测量时，GDI 返回的是已经截断的文字宽度。
            int labelWidth = TextRenderer.MeasureText(graphics, label, font, Size.Empty, flags).Width;
            int gap = window.LogicalToDeviceUnits(8);
            int available = title.Width - gap - iconSize - labelWidth;
            title.Width = Math.Min(TextRenderer.MeasureText(graphics, window.Text, font, Size.Empty, flags).Width,
                Math.Max(0, available));
            var eye = new Rectangle(title.Right + gap, title.Top, iconSize, title.Height);
            var caption = new Rectangle(eye.Right, title.Top, labelWidth, title.Height);
            Color gold = Color.FromArgb(245, 212, 147);
            TextRenderer.DrawText(graphics, "\uE7B3", watchSymbols, eye, gold, symbol);
            TextRenderer.DrawText(graphics, label, font, caption, gold, flags);
        }
        TextRenderer.DrawText(graphics, window.Text, font, title, Foreground, flags | TextFormatFlags.EndEllipsis);
    }

    public void Dispose()
    {
        _icon?.Dispose();
        _symbols.Dispose();
    }
}
