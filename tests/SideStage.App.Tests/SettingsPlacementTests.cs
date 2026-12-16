/*
 * 文件职责：验证标题栏入口的空间判断和动画轨迹。使用带负坐标的屏幕覆盖副屏位置。
 * 所有坐标均为物理像素，无需切换显示器或登录子会话。
 */
namespace SideStage.App.Tests;

[TestClass]
public sealed class SettingsPlacementTests
{
    private static readonly Rectangle Work = new(-1920, -100, 1920, 1080);

    /// <summary>上沿和右侧分别决定按钮及面板形式，右边正好放下和少一个像素都要判断准确。</summary>
    [TestMethod]
    [DataRow(96)]
    [DataRow(120)]
    [DataRow(144)]
    [DataRow(192)]
    public void TopAndRightAreIndependent(int dpi)
    {
        var host = new Rectangle(-1900, 50, 960, 640);
        var initial = SettingsPlacement.Measure(host, Work, dpi, false, SettingsEntryStyle.Paperclip);
        Assert.IsTrue(initial.Outside);
        Assert.AreEqual(SettingsEntryStyle.Paperclip, initial.Style);
        host.X += Work.Right - initial.Wing.Right;
        host.Y = Work.Top;
        var top = SettingsPlacement.Measure(host, Work, dpi, false, SettingsEntryStyle.Paperclip);
        Assert.IsTrue(top.Outside);
        Assert.AreEqual(SettingsEntryStyle.Standard, top.Style);
        host.Offset(1, 140);
        var right = SettingsPlacement.Measure(host, Work, dpi, false, SettingsEntryStyle.Paperclip);
        Assert.IsFalse(right.Outside);
        Assert.AreEqual(SettingsEntryStyle.Paperclip, right.Style);
        var full = SettingsPlacement.Measure(host, Work, dpi, true, SettingsEntryStyle.Brass);
        Assert.IsFalse(full.Outside);
        Assert.AreEqual(SettingsEntryStyle.Standard, full.Style);
    }

    /// <summary>齿轮水平前进时转角和位移同步。先转完一圈，再从左到右展开设置页。</summary>
    [TestMethod]
    public void RollsBeforeRevealing()
    {
        var layout = SettingsPlacement.Measure(new(-1800, 50, 960, 640), Work, 96, false, SettingsEntryStyle.Brass);
        var middle = layout.Frame(70);
        var arrival = layout.Frame(140);
        Assert.AreEqual(216, layout.Travel);
        Assert.AreEqual(layout.Start.Y, middle.Bounds.Y);
        Assert.AreEqual(layout.Start.X + 108, middle.Bounds.X);
        Assert.AreEqual(180f, middle.Angle);
        Assert.AreEqual(360f, arrival.Angle);
        Assert.AreEqual(0f, arrival.Reveal);
        Assert.AreEqual(arrival.Bounds, layout.Frame(240).Bounds);
        Assert.AreEqual(1f, layout.Frame(240).Reveal);
    }
}
