/*
 * 文件职责：在不创建预览窗口的情况下验证关窗确认、目标变化及主桌面排除规则。
 * 测试边界：使用内存快照和记录回调，不读取登录身份或向 Windows 发送注销请求。
 */
using SideStage.Core.Sessions;

namespace SideStage.App.Tests;

/// <summary>关闭窗口不自动等同于授权注销任何当前存在的子会话。</summary>
[TestClass]
public sealed class PreviewCloseTests
{
    private static readonly SessionSnapshot Parent = new(new(1), SessionConnectionState.Active, false, DateTimeOffset.UtcNow);
    private static readonly SessionSnapshot Child = Parent with { Id = new(2), IsChildSession = true };

    /// <summary>只有系统确认的、属于当前连接的非主桌面子会话可以成为注销目标。</summary>
    [TestMethod]
    public void RejectsUnknownForeignOrParentTargets()
    {
        int reads = 0;
        Func<SessionSnapshot> read = () => { reads++; return Parent; };
        Assert.IsFalse(SessionStatus.MatchesChild(null, Child.Id, read));
        Assert.IsFalse(SessionStatus.MatchesChild(Child with { StateQueryError = 5 }, Child.Id, read));
        Assert.IsFalse(SessionStatus.MatchesChild(Child with { IsChildSession = false }, Child.Id, read));
        Assert.IsFalse(SessionStatus.MatchesChild(Child, new SessionId(3), read));
        Assert.AreEqual(0, reads);
        Assert.IsFalse(SessionStatus.MatchesChild(Child with { Id = Parent.Id }, Parent.Id, read));
        Assert.IsTrue(SessionStatus.MatchesChild(Child, Child.Id, read));
    }

    /// <summary>用户同意后目标被替换或连接已断开，原确认都不能授权实际注销。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RevalidatesTargetAfterConfirmation(bool stillConnected)
    {
        int reads = 0, logoffs = 0;
        Assert.ThrowsExactly<InvalidOperationException>(() => PreviewClose.Confirm(
            () => ++reads == 1 ? (true, Child.Id) : (stillConnected, stillConnected ? new SessionId(3) : null),
            target => target == Child.Id, _ => logoffs++));
        Assert.AreEqual(2, reads);
        Assert.AreEqual(0, logoffs);
    }

    /// <summary>用户取消保留窗口；允许关闭未核验的连接也不授予注销能力。</summary>
    [TestMethod]
    public void OnlyExplicitlyConfirmedBoundTargetIsLoggedOff()
    {
        var calls = new List<SessionId>();
        Assert.IsFalse(PreviewClose.Confirm(() => (true, Child.Id), _ => false, calls.Add));
        Assert.IsTrue(PreviewClose.Confirm(() => (true, null), id => id == null, calls.Add));
        Assert.IsTrue(PreviewClose.Confirm(() => (false, null), _ => throw new InvalidOperationException(), calls.Add));
        Assert.IsEmpty(calls);
        Assert.IsTrue(PreviewClose.Confirm(() => (true, Child.Id), id => id == Child.Id, calls.Add));
        CollectionAssert.AreEqual(new[] { Child.Id }, calls);
    }
}
