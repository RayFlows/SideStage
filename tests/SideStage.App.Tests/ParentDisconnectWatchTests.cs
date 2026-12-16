/*
 * 文件名称：ParentDisconnectWatchTests.cs
 * 文件职责：验证窗口监听的远程断开周期、锁屏排除和开关持久化。
 * 测试边界：通知由测试直接传入，注册表使用本次随机子项，不修改真实用户设置。
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;
using SideStage.Core.Sessions;

namespace SideStage.App.Tests;

/// <summary>覆盖用户能直接观察到的恢复设置和窗口通知行为。</summary>
[TestClass]
public sealed class ParentDisconnectWatchTests
{
    private static readonly SessionSnapshot Parent = new(new(1), SessionConnectionState.Active, false,
        DateTimeOffset.UtcNow) { IsLocked = false };
    private static readonly SessionId Child = new(2);

    /// <summary>只响应已绑定子会话的本轮断开；重复消息和延迟采样都不能让同一轮再次恢复。</summary>
    [TestMethod]
    public void OneAttemptPerRemoteDisconnect()
    {
        var watch = new ParentDisconnectWatch();
        watch.Observe(Parent, Child);
        watch.Observe(Parent with { ConnectionState = SessionConnectionState.Disconnected }, null);
        Assert.AreEqual(Child, watch.TakeDisconnect());
        watch.Observe(Parent, Child);
        Assert.IsNull(watch.TakeDisconnect());
        watch.OnRemoteConnect();
        watch.Observe(Parent, Child);
        Assert.AreEqual(Child, watch.TakeDisconnect());
    }

    /// <summary>锁屏、撤销绑定及关闭后再开启时，都必须等到下一次活动桌面的核验。</summary>
    [TestMethod]
    public void LockOrWithdrawnTargetDoesNotRecover()
    {
        var watch = new ParentDisconnectWatch();
        watch.Observe(Parent, Child);
        watch.OnLock();
        watch.Observe(Parent, Child);
        Assert.IsNull(watch.TakeDisconnect());
        watch.OnRemoteConnect();
        watch.Observe(Parent with { IsLocked = true }, Child);
        Assert.IsNull(watch.TakeDisconnect());
        watch.OnRemoteConnect();
        watch.Observe(Parent, Child);
        watch.ClearTarget();
        Assert.IsNull(watch.TakeDisconnect());
    }

    /// <summary>锁屏、无权限及重复断开均不得触发恢复；已断开后才收到的锁屏不丢失绑定。</summary>
    [TestMethod]
    public async Task OnlyEligibleRemoteDisconnectCanStartRecovery()
    {
        var attempts = new List<SessionId>();
        var messages = new List<LogLevel>();
        var recovery = new ParentRecovery((id, _) =>
        {
            attempts.Add(id);
            return Task.FromResult((true, "输入正常"));
        }, (_, level) => messages.Add(level));
        recovery.Observe(Parent, Child);
        recovery.OnLock(disconnected: false);
        recovery.OnUnlock();
        await recovery.OnRemoteDisconnectAsync(true);
        recovery.OnRemoteConnect();
        recovery.Observe(Parent, Child);
        await recovery.OnRemoteDisconnectAsync(false);
        await recovery.OnRemoteDisconnectAsync(true);
        Assert.IsEmpty(attempts);

        recovery.OnRemoteConnect();
        recovery.Observe(Parent, Child);
        recovery.OnLock(disconnected: true);
        await recovery.OnRemoteDisconnectAsync(true);
        await recovery.OnRemoteDisconnectAsync(true);
        CollectionAssert.AreEqual(new[] { Child }, attempts);
        CollectionAssert.AreEqual(new[] { LogLevel.Info }, messages);
    }

    /// <summary>重新连接时撤销原有恢复；即使系统迟到返回成功，也不能向新会话报告。</summary>
    [TestMethod]
    public async Task LateRecoveryResultIsIgnoredAfterReconnect()
    {
        var result = new TaskCompletionSource<(bool, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        var messages = new List<string>();
        var recovery = new ParentRecovery((_, token) =>
        {
            observed = token;
            return result.Task;
        }, (message, _) => messages.Add(message));
        recovery.Observe(Parent, Child);
        Task pending = recovery.OnRemoteDisconnectAsync(true);
        recovery.OnRemoteConnect();
        Assert.IsTrue(observed.IsCancellationRequested);
        result.SetResult((true, "旧连接结果"));
        await pending;
        Assert.IsEmpty(messages);
    }

    /// <summary>首次默认开启，后续读取用户上次明确选择的值。</summary>
    [TestMethod]
    public void PreferenceDefaultsOnAndPersistsBothValues()
    {
        string path = $@"Software\SideStage.Tests\{Guid.NewGuid():N}";
        try
        {
            Assert.IsTrue(RecoveryPreferences.Read(path));
            RecoveryPreferences.Write(path, false);
            Assert.IsFalse(RecoveryPreferences.Read(path));
            RecoveryPreferences.Write(path, true);
            Assert.IsTrue(RecoveryPreferences.Read(path));
        }
        finally { Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false); }
    }
}
