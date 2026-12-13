/*
 * 文件职责：验证设置快捷键对系统资源的占用、冲突和释放。
 * 测试约束：只使用独立窗口和临时组合，不向用户正在操作的程序发送按键。
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;

using SideStage.Input;

namespace SideStage.App.Tests;

[TestClass]
public sealed class SettingsHotkeyTests
{
    /// <summary>验证与另一窗口发生冲突时原键仍归宿主所有，换键及清空后旧键可立即被重新占用。</summary>
    [STATestMethod]
    public void ConflictPreservesOriginalBinding()
    {
        using var window = new Form();
        using var second = new Form();
        var shortcut = new SettingsHotkey();
        var competitor = new SettingsHotkey();
        const Keys first = Keys.Control | Keys.Shift | Keys.Alt | Keys.F6;
        const Keys next = Keys.Control | Keys.Shift | Keys.Alt | Keys.F7;
        try
        {
            Assert.IsTrue(shortcut.TryBind(window.Handle, first));
            Assert.IsTrue(competitor.TryBind(second.Handle, next));
            Assert.IsFalse(shortcut.TryBind(window.Handle, next));
            Assert.IsFalse(competitor.TryBind(second.Handle, first));
            competitor.Release();
            Assert.IsTrue(shortcut.TryBind(window.Handle, next));
            Assert.IsTrue(competitor.TryBind(second.Handle, first));
            Assert.IsTrue(shortcut.TryBind(window.Handle, Keys.None));
            Assert.IsTrue(competitor.TryBind(second.Handle, next));
        }
        finally { competitor.Release(); shortcut.Release(); }
    }

    /// <summary>拒绝单字母及系统保留键，格式化后的主键盘数字与用户键帽一致。</summary>
    [TestMethod]
    public void ChordsPreserveTypingAndReservedKeys()
    {
        Assert.IsFalse(SettingsHotkey.IsAllowed(Keys.S));
        Assert.IsFalse(SettingsHotkey.IsAllowed(Keys.Shift | Keys.S));
        Assert.IsFalse(SettingsHotkey.IsAllowed(Keys.Control | Keys.F12));
        Assert.IsTrue(SettingsHotkey.IsAllowed(Keys.F8));
        Assert.AreEqual("Ctrl + Shift + W", SettingsHotkey.Describe(SettingsHotkey.WatchModeDefault));
        Assert.IsTrue(SettingsHotkey.IsAllowed(SettingsHotkey.WatchModeDefault));
        Assert.AreEqual("Ctrl + Alt + 8", SettingsHotkey.Describe(Keys.Control | Keys.Alt | Keys.D8));
    }
}
