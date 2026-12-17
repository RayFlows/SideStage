/*
 * 文件职责：验证 UU 串流恢复的顺序、提示、重试边界和取消行为。
 * 测试范围：内存中模拟串流变动和 RDP 连接状态，不请求管理员权限，不接触真实子会话。
 * 配置隔离：仅在偏好测试中创建独立的临时用户注册表键。
 */
using Microsoft.Win32;
using SideStage.Core.Sessions;

namespace SideStage.App.Tests;

/// <summary>按用户进入功能的方式检查每一次断开、恢复和重连。</summary>
[TestClass]
public sealed class RemoteControlTests
{
    private static readonly RemoteTarget Target = new(new(11), new(19));
    private static readonly RemoteStream Child = new(111, 222, 333, Target.Child);
    private static readonly RemoteStream Parent = new(111, 444, 555, Target.Parent);

    /// <summary>首次登录和已授权的运行时恢复都只中断一次。串流确认回主桌面后连回原目标。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task OnlineRecoveryReturnsToTheSameChild(bool first)
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(first ? RemoteCheck.FirstLogin : RemoteCheck.Monitor, Target, automatic: !first);
        CollectionAssert.AreEqual(new[] { "断开", "恢复", "重连" }, rig.Calls);
        Assert.AreEqual(RemoteLink.Connected, rig.Link);
        Assert.IsFalse(rig.Flow.Active || rig.Flow.Pending(Target));
        Assert.IsNull(rig.Flow.Progress);
        Assert.IsEmpty(rig.Warnings);
    }

    /// <summary>首次登录刚完成时，UU 可能还没有把主桌面上的进程换到子会话。</summary>
    [TestMethod]
    public async Task FirstLoginAllowsForDelayedSwitch()
    {
        var rig = new Fixture { Current = Parent };
        rig.OnDelay = ms => { if (ms == 1500) rig.Current = Child; };
        await rig.Flow.RunAsync(RemoteCheck.FirstLogin, Target);
        CollectionAssert.AreEqual(new[] { "断开", "恢复", "重连" }, rig.Calls);
    }

    /// <summary>准备连回时只发出一次连接，用户主动断开后则一直保持断开。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task OfflineIntentControlsReconnect(bool connect)
    {
        var rig = new Fixture { Link = RemoteLink.Disconnected };
        await rig.Flow.RunAsync(connect ? RemoteCheck.BeforeConnect : RemoteCheck.AfterDisconnect, Target);
        CollectionAssert.AreEqual(connect ? new[] { "恢复", "重连" } : new[] { "恢复" }, rig.Calls);
        Assert.AreEqual(connect ? RemoteLink.Connected : RemoteLink.Disconnected, rig.Link);
    }

    /// <summary>未安装、已在主桌面或属于其他用户的串流均保留原状，不妨碍已请求的连接。</summary>
    [TestMethod]
    public async Task UnrelatedStreamDoesNotInterruptConnection()
    {
        foreach (var stream in new RemoteStream?[] { null, Parent, Child with { Session = new(30) } })
        {
            var rig = new Fixture { Current = stream, Link = RemoteLink.Disconnected };
            await rig.Flow.RunAsync(RemoteCheck.BeforeConnect, Target);
            await rig.Flow.RunAsync(RemoteCheck.FirstLogin, Target);
            await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
            CollectionAssert.AreEqual(new[] { "重连" }, rig.Calls);
        }
    }

    /// <summary>稍后处理会留下手动入口。窗口暂时不在前台时，下一轮还需要询问。</summary>
    [TestMethod]
    public async Task DeferredPromptRemainsAvailableForManualRecovery()
    {
        var rig = new Fixture { Choice = null };
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        rig.Choice = false;
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        CollectionAssert.AreEqual(new[] { "询问", "询问" }, rig.Calls);
        Assert.IsTrue(rig.Flow.Pending(Target));
        Assert.IsFalse(rig.Flow.Pending(new(Target.Parent, new(35))));
        rig.Choice = true;
        await rig.Flow.RunAsync(RemoteCheck.Manual, Target);
        CollectionAssert.AreEqual(new[] { "询问", "询问", "询问", "断开", "恢复", "重连" }, rig.Calls);
        Assert.IsFalse(rig.Flow.Pending(Target));
    }

    /// <summary>两次观察间或用户确认期间，同一编号的进程已经重启时，确认只对原实例生效。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ReplacedProcessInvalidatesConfirmation(bool duringPrompt)
    {
        var rig = new Fixture();
        var next = Child with { Created = Child.Created + 1 };
        if (duringPrompt) rig.OnPrompt = () => rig.Current = next;
        else rig.OnDelay = _ => rig.Current = next;
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        CollectionAssert.AreEqual(duringPrompt ? new[] { "询问" } : Array.Empty<string>(), rig.Calls);
        Assert.AreEqual(RemoteLink.Connected, rig.Link);
    }

    /// <summary>用户确认期间或断开以后，原子会话消失时禁止再操作串流，也禁止连接新目标。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task TargetChangeStopsRecovery(bool duringPrompt)
    {
        var rig = new Fixture();
        if (duringPrompt) rig.OnPrompt = () => rig.Link = RemoteLink.Invalid;
        else rig.OnDelay = ms => { if (ms == 1000) rig.Link = RemoteLink.Invalid; };
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        CollectionAssert.AreEqual(duringPrompt ? new[] { "询问" } : new[] { "询问", "断开" }, rig.Calls);
    }

    /// <summary>Windows 迟迟未报告断开时，不能直接操作串流或发出另一条连接。</summary>
    [TestMethod]
    public async Task UnconfirmedDisconnectTimesOut()
    {
        var rig = new Fixture { AfterDisconnect = RemoteLink.Changing };
        await rig.Flow.RunAsync(RemoteCheck.FirstLogin, Target);
        CollectionAssert.AreEqual(new[] { "断开" }, rig.Calls);
        Assert.IsNotEmpty(rig.Warnings);
        Assert.IsFalse(rig.Flow.Active);
    }

    /// <summary>恢复异常、超时或新进程仍在子会话时接回原预览，连续观察同一异常不会重复断开。</summary>
    [TestMethod]
    [DataRow("拒绝")]
    [DataRow("超时")]
    [DataRow("切回子会话")]
    public async Task RecoveryFailureStillReconnectsOnce(string failure)
    {
        var rig = new Fixture
        {
            Reject = failure == "拒绝",
            Replacement = failure == "超时" ? null : Child with { ProcessId = 999 }
        };
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        Assert.IsNotEmpty(rig.Warnings);
        rig.Current = Child;
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        CollectionAssert.AreEqual(new[] { "断开", "恢复", "重连" }, rig.Calls);
        Assert.IsTrue(rig.Flow.Pending(Target));
        Assert.IsFalse(rig.Flow.Active);
    }

    /// <summary>重连立刻又切回子会话时避免循环。随后观察到正常主桌面，才接受下一次独立异常。</summary>
    [TestMethod]
    public async Task HealthyObservationRearmsAutomaticRecovery()
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(RemoteCheck.FirstLogin, Target);
        rig.Current = Child with { ProcessId = 666 };
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        Assert.HasCount(3, rig.Calls);
        rig.Current = Parent;
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        Assert.IsFalse(rig.Flow.Pending(Target));
        rig.Current = Child;
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        Assert.HasCount(6, rig.Calls);
    }

    /// <summary>断开前、断开后以及等待新串流时都可取消，取消后的旧任务没有重连权限。</summary>
    [TestMethod]
    [DataRow(750, 0)]
    [DataRow(1000, 1)]
    [DataRow(500, 2)]
    public async Task CancellationTakesPriority(int cancelAt, int calls)
    {
        var rig = new Fixture();
        rig.OnDelay = ms => { if (ms == cancelAt) rig.Flow.Cancel(); };
        await rig.Flow.RunAsync(RemoteCheck.FirstLogin, Target);
        Assert.HasCount(calls, rig.Calls);
        Assert.IsFalse(rig.Flow.Active || rig.Flow.Pending(Target));
        Assert.IsEmpty(rig.Warnings);
    }

    /// <summary>用户开始新操作时，旧的异步查询即便忽略取消，也不能覆盖新操作进度或发起连接。</summary>
    [TestMethod]
    public async Task LateInspectionCannotSupersedeNewOperation()
    {
        var stale = new TaskCompletionSource<RemoteStream?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<RemoteStream?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rig = new Fixture { Link = RemoteLink.Disconnected, Read = () => stale.Task };
        var old = rig.Flow.RunAsync(RemoteCheck.BeforeConnect, Target);
        rig.Flow.Cancel();
        rig.Read = () => current.Task;
        var next = rig.Flow.RunAsync(RemoteCheck.AfterDisconnect, Target);
        stale.SetResult(Child);
        await old.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsTrue(rig.Flow.Active);
        current.SetResult(Parent);
        await next.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsFalse(rig.Flow.Active);
        Assert.IsEmpty(rig.Calls);
    }

    /// <summary>程序路径不匹配、未知发行商或同名目录下缺少文件均不能用来判断串流身份。</summary>
    [TestMethod]
    public void UnknownInstallationsAreRejected()
    {
        Assert.IsFalse(UuRemoteProvider.MatchesInstallation(null, null));
        Assert.IsFalse(UuRemoteProvider.MatchesInstallation("GameViewerService.exe", @"bin\GameViewerServer.exe"));
        Assert.IsFalse(UuRemoteProvider.MatchesInstallation(@"C:\a\GameViewerService.exe", @"C:\b\bin\GameViewerServer.exe"));
        Assert.IsFalse(UuPublisher.IsTrusted(typeof(RemoteControlTests).Assembly.Location));
    }

    /// <summary>升级后沿用偏好。首次使用或损坏配置时默认关闭，重新开启需要单独授权自动恢复。</summary>
    [TestMethod]
    public void PreferencesKeepAutomaticRecoveryOptIn()
    {
        string key = $@"Software\SideStage.Tests\{Guid.NewGuid():N}";
        try
        {
            Assert.AreEqual(default, RemoteControlPreferences.Read(key));
            foreach (var automatic in new[] { false, true })
            {
                var value = new RemoteControlPreferences(true, automatic);
                value.Write(key);
                Assert.AreEqual(value, RemoteControlPreferences.Read(key));
            }
            new RemoteControlPreferences(false, true).Write(key);
            Assert.AreEqual(default, RemoteControlPreferences.Read(key));
            using var stored = Registry.CurrentUser.CreateSubKey(key);
            stored.SetValue("UuMainDesktop", 9);
            Assert.AreEqual(default, RemoteControlPreferences.Read(key));
        }
        finally { Registry.CurrentUser.DeleteSubKey(key, false); }
    }

    /// <summary>将每个实际动作记入同一时间线，测试可以在指定等待点改变环境。</summary>
    private sealed class Fixture : IRemoteControlProvider, IRemoteControlHost
    {
        internal readonly RemoteControlCoordinator Flow;
        internal readonly List<string> Calls = [];
        internal readonly List<string> Warnings = [];
        internal RemoteLink Link = RemoteLink.Connected;
        internal RemoteLink AfterDisconnect = RemoteLink.Disconnected;
        internal RemoteStream? Current = Child, Replacement = Parent;
        internal bool? Choice = true;
        internal bool Reject;
        internal Action<int>? OnDelay;
        internal Action? OnPrompt;
        internal Func<Task<RemoteStream?>>? Read;

        /// <summary>注入可立即完成的等待函数，避免实际等待登录和超时。</summary>
        internal Fixture() => Flow = new(this, this, Delay);

        /// <summary>模拟经过一段时间，包括用户在等待中取消的情况。</summary>
        private Task Delay(int milliseconds, CancellationToken token)
        {
            OnDelay?.Invoke(milliseconds);
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        /// <summary>提供当前的串流快照或测试刻意推迟的查询结果。</summary>
        public Task<RemoteStream?> InspectAsync(CancellationToken token) => Read?.Invoke() ?? Task.FromResult(Current);

        /// <summary>记录一次精确命中的请求，模拟服务重新选择桌面。</summary>
        public Task ReleaseAsync(RemoteTarget target, RemoteStream stream, CancellationToken token)
        {
            Calls.Add(target == Target && stream == Current && Link == RemoteLink.Disconnected ? "恢复" : "目标错误");
            if (Reject) throw new UnauthorizedAccessException();
            Current = Replacement;
            return Task.CompletedTask;
        }

        /// <summary>只有本次测试的目标与模拟的桌面绑定。</summary>
        public RemoteLink ReadLink(RemoteTarget target) => target == Target ? Link : RemoteLink.Invalid;

        /// <summary>返回用户选择，并允许测试替换弹窗期间的目标。</summary>
        public bool? ConfirmRecovery()
        {
            Calls.Add(Flow.Active ? "弹窗占用了预览" : "询问");
            OnPrompt?.Invoke();
            return Choice;
        }

        /// <summary>模拟断开请求和 Windows 最终报告的状态。</summary>
        public void Disconnect(RemoteTarget target)
        {
            Calls.Add(ReadLink(target) == RemoteLink.Connected ? "断开" : "目标错误");
            Link = AfterDisconnect;
        }

        /// <summary>只接受原目标，禁止在未断开时另起一条连接。</summary>
        public void Reconnect(RemoteTarget target)
        {
            Calls.Add(ReadLink(target) == RemoteLink.Disconnected ? "重连" : "目标错误");
            Link = RemoteLink.Connected;
        }

        /// <summary>采集警告，便于区分正常取消和恢复失败。</summary>
        public void Report(string message, LogLevel level)
        {
            if (level == LogLevel.Warning) Warnings.Add(message);
        }
    }
}
