/*
 * 文件职责：在不创建预览窗口的情况下验证关窗确认、目标变化及主桌面排除规则。
 * 测试边界：使用内存快照和记录回调，不读取登录身份或向 Windows 发送注销请求。
 */
using Sidetto.Core.Sessions;

namespace Sidetto.App.Tests;

/// <summary>关闭窗口不自动等同于授权注销任何当前存在的子会话。</summary>
[TestClass]
public sealed class PreviewCloseTests
{
    private static readonly SessionSnapshot Parent = new(new(1), SessionConnectionState.Active, false, DateTimeOffset.UtcNow);
    private static readonly SessionSnapshot Child = Parent with { Id = new(2), IsChildSession = true };

    /// <summary>活动、锁屏或断开后保留的子会话都可以重新连接。监听器和正在销毁的会话没有可返回的桌面。</summary>
    [TestMethod]
    public void HomeRecognizesRetainedChildOnly()
    {
        SessionId? Existing(SessionSnapshot? child) => SessionStatus.ExistingChildId(child, Parent.Id);
        Assert.AreEqual(Child.Id, Existing(Child));
        Assert.AreEqual(Child.Id, Existing(Child with { IsLocked = true }));
        Assert.AreEqual(Child.Id, Existing(Child with { ConnectionState = SessionConnectionState.Disconnected }));
        Assert.AreEqual(Child.Id, Existing(Child with { ConnectionState = SessionConnectionState.Unknown, StateQueryError = 5 }));
        Assert.IsNull(Existing(null));
        Assert.IsNull(Existing(Child with { Id = new(0) }));
        Assert.IsNull(Existing(Child with { Id = Parent.Id }));
        Assert.IsNull(Existing(Child with { IsChildSession = false }));
        Assert.IsNull(Existing(Child with { ConnectionState = SessionConnectionState.Listen }));
        Assert.IsNull(Existing(Child with { ConnectionState = SessionConnectionState.Reset }));
        Assert.IsNull(Existing(Child with { ConnectionState = SessionConnectionState.Down }));
    }

    /// <summary>首页上即使确认关闭，子会话编号也只用于提醒，绝不交给注销操作。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void BackgroundChildIsOnlyUsedForReminder(bool confirm)
    {
        int reminders = 0;
        bool close = PreviewClose.Confirm(() => (false, Child.Id), _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), id =>
            {
                reminders++;
                Assert.AreEqual(Child.Id, id);
                return confirm;
            });
        Assert.AreEqual(confirm, close);
        Assert.AreEqual(1, reminders);
    }

    /// <summary>其他关窗场景都不需要保留提示。</summary>
    private static bool UnexpectedReminder(SessionId id) => throw new InvalidOperationException($"意外提醒子会话 {id.Value}");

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
            target => target == Child.Id, _ => logoffs++, UnexpectedReminder));
        Assert.AreEqual(2, reads);
        Assert.AreEqual(0, logoffs);
    }

    /// <summary>用户取消保留窗口；允许关闭未核验的连接也不授予注销能力。</summary>
    [TestMethod]
    public void OnlyExplicitlyConfirmedBoundTargetIsLoggedOff()
    {
        var calls = new List<SessionId>();
        Assert.IsFalse(PreviewClose.Confirm(() => (true, Child.Id), _ => false, calls.Add, UnexpectedReminder));
        Assert.IsTrue(PreviewClose.Confirm(() => (true, null), id => id == null, calls.Add, UnexpectedReminder));
        Assert.IsTrue(PreviewClose.Confirm(() => (false, null), _ => throw new InvalidOperationException(), calls.Add, UnexpectedReminder));
        Assert.IsEmpty(calls);
        Assert.IsTrue(PreviewClose.Confirm(() => (true, Child.Id), id => id == Child.Id, calls.Add, UnexpectedReminder));
        CollectionAssert.AreEqual(new[] { Child.Id }, calls);
    }
}
