/*
 * 文件职责：使用固定毫秒数验证连续按键、停留计时和收回时的反向动画。
 * 测试边界：不等待系统计时器，也不向用户的前台窗口发送按键。
 */
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App.Tests;

[TestClass]
public sealed class ShortcutBannerTests
{
    /// <summary>滑入和停留期间快速切换，入场轨迹保持一致，最后一次结果完整停留两秒。</summary>
    [TestMethod]
    public void BurstReplacesContentWithoutReplayingEntry()
    {
        var motion = new BannerMotion();
        var single = new BannerMotion();
        single.Restart(0);
        for (int i = 0; i < 32; i++)
        {
            motion.Restart(i * 10);
            Assert.AreEqual(single.Progress(i * 10), motion.Progress(i * 10));
        }
        Assert.AreEqual(1d, motion.Progress(2309));
        Assert.AreEqual(0d, motion.Progress(2475));
    }

    /// <summary>提示已收回一半时再次触发，第一帧的坐标和上一帧保持一致。</summary>
    [TestMethod]
    public void ReversesWithoutPositionJump()
    {
        var motion = new BannerMotion();
        motion.Restart(0);
        double y = motion.Progress(2330);
        Assert.IsTrue(y is > 0 and < 1);
        motion.Restart(2330);
        Assert.AreEqual(y, motion.Progress(2330), 0.0001);
        Assert.IsGreaterThan(y, motion.Progress(2350));
        Assert.AreEqual(1d, motion.Progress(2550));
        motion.Clear();
        Assert.AreEqual(0d, motion.Progress(2560));
    }

    /// <summary>未创建原生窗口时不能报告观看模式成功，也不应为一次状态检查发起连接。</summary>
    [STATestMethod]
    public void UnconnectedPreviewCannotClaimInputBlocked()
    {
        using var preview = new ChildSessionPreviewControl();
        Assert.IsFalse(preview.SetInputBlocked(true));
        Assert.IsFalse(preview.InputBlocked);
        Assert.IsFalse(preview.IsHandleCreated);
        Assert.IsNotNull(preview.LastInputBlockFailure);
    }
}
