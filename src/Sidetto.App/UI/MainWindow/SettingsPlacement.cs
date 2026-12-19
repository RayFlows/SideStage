/*
 * 文件职责：根据主窗位置、显示器工作区和 DPI 分别判断上方和右侧的可用空间。
 * 入口、外展面板与动画都用屏幕坐标。贴顶或最大化只改变本次显示，不写回用户配置。
 */
namespace Sidetto.App;

internal readonly record struct SettingsPlacement(SettingsEntryStyle Style, Rectangle Wing, Rectangle Start, int Travel)
{
    // 铜框内侧保留两个逻辑像素的暗边。纸面绘制和控件留边共用这一尺寸。
    internal const int WingPaperInset = BronzeWindowFrame.RimWidth + 2;
    internal const int WingContentWidth = 348;
    internal static readonly Color WingPaper = Color.FromArgb(238, 228, 210);

    internal bool Outside => !Wing.IsEmpty;
    internal int RollTime => Travel > 0 ? 140 : 0;
    internal int Duration => RollTime > 0 ? 240 : 130;

    /// <summary>把齿轮放在最小化键左侧。预留外框两边的圆角内沿，使内外两种布局中的设置行等宽。</summary>
    internal static SettingsPlacement Measure(Rectangle host, Rectangle work, int dpi, bool maximized, SettingsEntryStyle choice)
    {
        float scale = dpi / 96f;
        int rim = BronzeWindowFrame.ContentInset(scale, false);
        int gap = (int)Math.Round(8 * scale);
        int width = (int)Math.Round(WingContentWidth * scale) + 2 * BronzeWindowFrame.ContentInset(scale, false, WingPaperInset);
        Rectangle wing = new(host.Right + gap, host.Top, width, host.Height);
        if (maximized || wing.Right > work.Right || wing.Left < work.Left) wing = Rectangle.Empty;
        bool clip = choice == SettingsEntryStyle.Paperclip;
        int top = host.Top - (int)Math.Ceiling((clip ? 37 : 36) * scale);
        if (maximized || top < work.Top || choice == SettingsEntryStyle.Standard)
            return new(SettingsEntryStyle.Standard, wing, Rectangle.Empty, 0);
        int left = host.Right - rim - (int)Math.Round((clip ? 223 : 195) * scale);
        Rectangle start = new(left, top, (int)Math.Round((clip ? 82 : 62) * scale),
            (int)Math.Round((clip ? 81 : 62) * scale));
        int travel = clip || wing.IsEmpty ? 0 : wing.Left + (int)Math.Round(30 * scale) - start.Width / 2 - start.Left;
        return new(choice, wing, start, travel);
    }

    /// <summary>滚动和转角取同一时间比例，齿轮到达外展页左上角时转满一圈，再展开页面。</summary>
    internal (Rectangle Bounds, float Angle, float Reveal) Frame(double milliseconds)
    {
        float progress = (float)Math.Clamp(milliseconds / (RollTime > 0 ? RollTime : Duration), 0, 1);
        float reveal = (float)Math.Clamp((milliseconds - RollTime) / (Duration - RollTime), 0, 1);
        Rectangle face = Start;
        face.X += (int)Math.Round(Travel * progress);
        float angle = progress * (Travel > 0 ? 360 : Style == SettingsEntryStyle.Paperclip ? 45 : 60);
        return (face, angle, 1 - (1 - reveal) * (1 - reveal));
    }
}
