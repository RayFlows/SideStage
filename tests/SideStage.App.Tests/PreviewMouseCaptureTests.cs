/*
 * 文件职责：验证游戏鼠标在画面、Alt 和窗口边界之间切换时采用的光标范围。
 * 测试只使用屏幕坐标，不改变本机窗口焦点和正在运行的子会话。
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SideStage.App.Tests;

[TestClass]
public sealed class PreviewMouseCaptureTests
{
    /// <summary>复现场景：一直向右转视角，停手后仅靠键盘打开菜单，首个自由坐标仍是游戏锁点。</summary>
    [TestMethod]
    public void OpenInventoryWithoutMovingStartsAtGameLock()
    {
        Rectangle frame = new(120, 80, 960, 540);
        Rectangle screen = new(0, 0, 1920, 1080);
        Point lockPoint = new(604, 354);
        Point pointer = new(frame.Right - 1, 250);
        var locked = PreviewMouseCapture.CaptureBounds(frame, screen, pointer, true, false, lockPoint);
        Assert.AreEqual(new Rectangle(lockPoint, new Size(1, 1)), locked);
        // 持续向右推到允许范围的最右像素，此时只切换菜单，不再产生鼠标消息。
        pointer = new(locked.Right - 1, locked.Top);
        Assert.AreEqual(frame, PreviewMouseCapture.CaptureBounds(frame, screen, pointer, true, false, null));
        Assert.AreEqual(lockPoint, pointer);
        Assert.AreEqual(Rectangle.Empty, PreviewMouseCapture.CaptureBounds(frame, screen, pointer, true, true, lockPoint));
    }

    /// <summary>覆盖窗口内自由移动、按下 Alt、在窗口外松手以及返回画面的连续操作。</summary>
    [TestMethod]
    public void AltReleaseOutsideWaitsForPointerToReturn()
    {
        Rectangle screen = new(-1920, 0, 3840, 1080);
        Rectangle frame = new(-900, 30, 820, 700);
        Point inside = new(-850, 50);
        Point outside = new(frame.Right, frame.Top);
        Assert.AreEqual(frame, PreviewMouseCapture.CaptureBounds(frame, screen, inside, false, false));
        Assert.AreEqual(Rectangle.Empty, PreviewMouseCapture.CaptureBounds(frame, screen, inside, true, true));
        Assert.AreEqual(Rectangle.Empty, PreviewMouseCapture.CaptureBounds(frame, screen, outside, false, false));
        Assert.AreEqual(frame, PreviewMouseCapture.CaptureBounds(frame, screen, inside, false, false));
    }

    /// <summary>窗口缩小时同步新范围，保留外部原有限制，画面完全不可见时归还光标。</summary>
    [TestMethod]
    public void ActiveCaptureUsesResizedVisibleIntersection()
    {
        Rectangle original = new(10, 20, 80, 60);
        Rectangle viewport = new(50, 40, 160, 130);
        Point oldPointer = new(20, 25);
        Assert.AreEqual(new Rectangle(50, 40, 40, 40),
            PreviewMouseCapture.CaptureBounds(viewport, original, oldPointer, true, false));
        viewport.Offset(300, 0);
        Assert.AreEqual(Rectangle.Empty, PreviewMouseCapture.CaptureBounds(viewport, original, oldPointer, true, false));
    }
}
