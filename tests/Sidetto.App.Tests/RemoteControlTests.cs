/*
 * 文件职责：验证 UU 串流恢复和 ToDesk 自动切换的顺序、提示、重试边界和取消行为。
 * 测试范围：内存中模拟串流变动和 RDP 连接状态，不请求管理员权限，不接触真实子会话。
 * 配置隔离：仅在偏好测试中创建独立的临时用户注册表键。
 */
using Microsoft.Win32;
using Sidetto.Core.Sessions;

namespace Sidetto.App.Tests;

/// <summary>按用户进入功能的方式检查每一次断开、恢复和重连。</summary>
[TestClass]
public sealed class RemoteControlTests
{
    private static readonly RemoteTarget Target = new(new(11), new(19));
    private static readonly RemoteStream Child = new(111, 222, 333, Target.Child);
    private static readonly RemoteStream Parent = new(111, 444, 555, Target.Parent);
    private static readonly PrimaryDisplayMode Original = new("DISPLAY1", "monitor-a", new(2560, 1440), 144, 0);
    private static readonly PrimaryDisplayMode Reduced = Original with { Pixels = new(1920, 1080), Refresh = 60 };

    /// <summary>主桌面仅授权助手时，读取 UU 状态不会弹窗或自动断开。旧状态的操作不能影响新的串流。</summary>
    [TestMethod]
    public async Task AssistantUuObservationAndStaleConfirmation()
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, observeOnly: true);
        Assert.AreEqual(Child, rig.Flow.UuStream);
        Assert.IsEmpty(rig.Calls);
        rig.Current = Child with { Created = Child.Created + 1 };
        await rig.Flow.RunAsync(RemoteCheck.AssistantUu, Target);
        Assert.IsEmpty(rig.Calls);
        await rig.Flow.RunAsync(RemoteCheck.AssistantUu, Target);
        CollectionAssert.AreEqual(new[] { "断开", "恢复", "重连" }, rig.Calls);
    }

    /// <summary>只有助手获得授权时的手动请求可以触发交接，读取状态期间保持原连接。</summary>
    [TestMethod]
    public async Task AssistantObservationDoesNotEnableToDeskAutoRestore()
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target, observeOnly: true);
        Assert.AreEqual(Child, rig.Flow.ToDeskStream);
        Assert.IsEmpty(rig.Calls);
        rig.OnDelay = ms => { if (ms == 500) rig.Current = Parent; };
        await rig.Flow.RunAsync(RemoteCheck.AssistantToDesk, Target);
        CollectionAssert.AreEqual(new[] { "断开", "重连" }, rig.Calls);
        Assert.AreEqual(Parent, rig.Flow.ToDeskStream);
    }

    /// <summary>暂停到期的瞬间不打断原来的串流，只对下一条远控连接恢复自动处理。</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExpiredPausePreservesCurrentStream(bool toDesk)
    {
        var rig = new Fixture();
        var source = toDesk ? RemoteCheck.ToDesk : RemoteCheck.Monitor;
        rig.Flow.ChangePause(AssistantAction.Pause15);
        await rig.Flow.RunAsync(source, Target, automatic: true);
        rig.Flow.RefreshPause(Environment.TickCount64 + 910000);
        Assert.IsFalse(rig.Flow.Pause.Paused);
        await rig.Flow.RunAsync(source, Target, automatic: true);
        await rig.Flow.RunAsync(source, Target, automatic: true);
        Assert.IsEmpty(rig.Calls);
        rig.Current = Child with { Created = Child.Created + 1 };
        if (toDesk) rig.OnDelay = ms => { if (ms == 500) rig.Current = Parent; };
        await rig.Flow.RunAsync(source, Target, automatic: true);
        Assert.AreEqual("断开", rig.Calls.First());
        Assert.AreEqual("重连", rig.Calls.Last());
    }

    /// <summary>用户阅读助手期间撤销权限，迟到的查询结果不能触发主窗口断开。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RevokeBeforeAssistantRecovery(bool toDesk)
    {
        var rig = new Fixture();
        rig.OnDelay = _ => rig.Flow.RevokeAssistant();
        await rig.Flow.RunAsync(toDesk ? RemoteCheck.AssistantToDesk : RemoteCheck.AssistantUu, Target);
        Assert.IsEmpty(rig.Calls);
        Assert.IsFalse(rig.Flow.AssistantRequest);
    }

    /// <summary>只在临时断开预览时显示重连页。主动连接和主动断开期间的 UU 检查留在首页。</summary>
    [TestMethod]
    [DataRow("FirstLogin")]
    [DataRow("Manual")]
    [DataRow("Monitor")]
    [DataRow("ToDesk")]
    [DataRow("BeforeConnect")]
    [DataRow("AfterDisconnect")]
    public async Task ReconnectScreenFollowsTheInterruptedPreview(string source)
    {
        var reason = Enum.Parse<RemoteCheck>(source);
        bool interrupted = reason is not (RemoteCheck.BeforeConnect or RemoteCheck.AfterDisconnect);
        var rig = new Fixture { Link = interrupted ? RemoteLink.Connected : RemoteLink.Disconnected, AfterDisconnect = RemoteLink.Changing };
        List<PreviewProgress> seen = [];
        rig.OnDelay = ms =>
        {
            if (rig.Flow.Progress is { ReconnectDetail: not null } step && !seen.Contains(step)) seen.Add(step);
            if (ms == 200) rig.Link = RemoteLink.Disconnected;
            if (reason == RemoteCheck.ToDesk && ms == 500) rig.Current = Parent;
        };
        await rig.Flow.RunAsync(reason, Target, automatic: true);
        if (interrupted)
        {
            string app = reason == RemoteCheck.ToDesk ? "ToDesk" : "UU 远程";
            CollectionAssert.AreEqual(new[] { PreviewProgress.PrepareRemote(app),
                reason == RemoteCheck.ToDesk ? PreviewProgress.RestoreToDesk : PreviewProgress.RestoreUu,
                PreviewProgress.ResumeRemote(app, true) }, seen);
        }
        else Assert.IsEmpty(seen);
        Assert.IsNull(rig.Flow.Progress);
    }

    /// <summary>恢复请求失败或始终没有观察到远控切回时，重连页须保留对应应用和未确认的提示。</summary>
    [TestMethod]
    [DataRow("UU 远程", true)]
    [DataRow("UU 远程", false)]
    [DataRow("ToDesk", false)]
    public async Task ReconnectingDoesNotImplyDesktopRecovery(string app, bool reject)
    {
        var rig = new Fixture { Reject = reject, Replacement = null };
        PreviewProgress? resume = null;
        rig.OnDelay = ms =>
        {
            if (ms == 500 && rig.Link == RemoteLink.Connected) resume = rig.Flow.Progress;
        };
        await rig.Flow.RunAsync(app == "ToDesk" ? RemoteCheck.ToDesk : RemoteCheck.Manual, Target);
        Assert.AreEqual(PreviewProgress.ResumeRemote(app, false), resume);
        StringAssert.Contains(resume?.ReconnectDetail, "未能确认");
        Assert.IsNull(rig.Flow.Progress);
    }

    /// <summary>手机在 Sidetto 连回后马上发起下一次远控，两次连接之间可能没有常规轮询。</summary>
    [TestMethod]
    public async Task ToDeskReconnectsOnlyOurPreviewForEachNewConnection()
    {
        var rig = new Fixture { Current = Parent, Read = () => throw new AssertFailedException("不应查询 UU") };
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        Assert.IsEmpty(rig.Calls);
        for (int round = 1; round <= 2; round++)
        {
            rig.Current = Child with { Created = Child.Created + round * 1000 };
            int samples = 0;
            rig.OnDelay = ms =>
            {
                if (ms != 500 || rig.Link != RemoteLink.Disconnected) return;
                Assert.IsTrue(rig.Flow.Active && rig.Flow.CheckingToDesk);
                // 子会话的进程先退出，期间主桌面还只有常驻窗口。
                rig.Current = ++samples < 3 ? null : Parent with { Created = Parent.Created + round * 1000 };
            };
            await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
            Assert.AreEqual(4, samples);
            Assert.IsFalse(rig.Flow.Active || rig.Flow.CheckingToDesk || rig.Flow.Pending(Target));
            Assert.AreEqual(RemoteLink.Connected, rig.Link);
            Assert.HasCount(round * 2, rig.Calls);
        }
        CollectionAssert.AreEqual(new[] { "断开", "重连", "断开", "重连" }, rig.Calls);
        Assert.IsEmpty(rig.Warnings);
        Assert.AreEqual(0, rig.Restores);
    }

    /// <summary>Sidetto 刚连回去，ToDesk 就跟回了子会话。即使远控进程换了，也保留当前连接。</summary>
    [TestMethod]
    public async Task ToDeskReturningWithPreviewDoesNotCauseReconnectLoop()
    {
        var rig = new Fixture();
        rig.OnDelay = ms =>
        {
            if (ms != 500) return;
            rig.Current = rig.Link == RemoteLink.Disconnected ? Parent : Child with { ProcessId = 777, Created = 888 };
        };
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        CollectionAssert.AreEqual(new[] { "断开", "重连" }, rig.Calls);
    }

    /// <summary>切换超时也要尝试接回原子会话。手机没有结束这次远控时禁止循环断开。</summary>
    [TestMethod]
    public async Task ToDeskTimeoutDoesNotInterruptSameCallAgain()
    {
        var rig = new Fixture();
        rig.OnDelay = ms => { if (ms == 500) rig.Current = Parent with { ServiceId = 999 }; };
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        Assert.HasCount(1, rig.Warnings);
        rig.Current = Child with { ProcessId = 2222 };
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        CollectionAssert.AreEqual(new[] { "断开", "重连" }, rig.Calls);
        rig.Current = null;
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        rig.Current = Child with { Created = Child.Created + 1 };
        rig.OnDelay = ms => { if (ms == 500) rig.Current = Parent; };
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        CollectionAssert.AreEqual(new[] { "断开", "重连", "断开", "重连" }, rig.Calls);
    }

    /// <summary>观察阶段撤销授权、进程替换、其他会话和用户主动断开都优先于自动恢复。</summary>
    [TestMethod]
    [DataRow("关闭开关", 0)]
    [DataRow("进程替换", 0)]
    [DataRow("其他会话", 0)]
    [DataRow("已断开", 0)]
    [DataRow("手动断开", 1)]
    [DataRow("目标变化", 1)]
    public async Task ToDeskChecksOwnershipAndCancellation(string situation, int expected)
    {
        var rig = new Fixture();
        if (situation == "其他会话") rig.Current = Child with { Session = new(30) };
        if (situation == "已断开") rig.Link = RemoteLink.Disconnected;
        rig.OnDelay = ms =>
        {
            if (ms == 750 && situation == "关闭开关") rig.Flow.CancelToDeskCheck();
            if (ms == 750 && situation == "进程替换") rig.Current = Child with { Created = 666 };
            if (ms == 500 && situation == "手动断开") rig.Flow.Cancel();
            if (ms == 500 && situation == "目标变化") rig.Link = RemoteLink.Invalid;
        };
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        Assert.HasCount(expected, rig.Calls);
        Assert.IsFalse(rig.Flow.Active || rig.Flow.CheckingToDesk);
        Assert.IsNull(rig.Flow.Progress);
    }

    /// <summary>同一窗口两款远控同时检查时，只允许其中一项交接预览。</summary>
    [TestMethod]
    public async Task ToDeskDoesNotCompeteWithUu()
    {
        var rig = new Fixture();
        var pending = new TaskCompletionSource<RemoteStream?>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Read = () => pending.Task;
        var checking = rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        await rig.Flow.RunAsync(RemoteCheck.ToDesk, Target);
        rig.Flow.CancelToDeskCheck();
        pending.SetResult(Parent);
        await checking;
        Assert.IsEmpty(rig.Calls);
        Assert.IsFalse(rig.Flow.Active || rig.Flow.CheckingToDesk);
    }

    /// <summary>先完成 RDP 重连，再模拟一段时间后手机才连回 UU。恢复原分辨率和刷新率后，第二次变化留给用户。</summary>
    [TestMethod]
    [DataRow("Manual")]
    [DataRow("Monitor")]
    [DataRow("FirstLogin")]
    [DataRow("BeforeConnect")]
    [DataRow("AfterDisconnect")]
    public async Task PhoneReconnectRestoresOriginalScreenOnce(string reason)
    {
        var rig = new Fixture();
        var source = Enum.Parse<RemoteCheck>(reason);
        if (source is RemoteCheck.BeforeConnect or RemoteCheck.AfterDisconnect) rig.Link = RemoteLink.Disconnected;
        await rig.Flow.RunAsync(source, Target, automatic: true);
        Assert.IsFalse(rig.Flow.Active);
        Assert.AreEqual(0, rig.Restores);
        rig.Now += 16_000;
        rig.Screen = Reduced;
        await rig.Flow.DisplayChangedAsync();
        Assert.AreEqual(Original, rig.Screen);
        Assert.AreEqual(1, rig.Restores);
        Assert.AreEqual(source == RemoteCheck.AfterDisconnect ? RemoteLink.Disconnected : RemoteLink.Connected, rig.Link);
        rig.Screen = Reduced;
        await rig.Flow.DisplayChangedAsync();
        Assert.AreEqual(Reduced, rig.Screen);
        Assert.AreEqual(1, rig.Restores);
        Assert.IsEmpty(rig.Warnings);
    }

    /// <summary>串流启动时主屏已经被改变，补查可以覆盖窗口尚未开始处理通知的时间。</summary>
    [TestMethod]
    public async Task ChangeDuringHandoffIsAlsoDetected()
    {
        var rig = new Fixture();
        rig.OnDelay = ms => { if (ms == 1000) rig.Screen = Reduced; };
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        Assert.AreEqual(Original, rig.Screen);
        Assert.AreEqual(1, rig.Restores);
    }

    /// <summary>手机重连恰好遇到 Windows 切换桌面时，只有原来的子会话重新就绪才允许还原。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ChangingSessionMustSettleBeforeRestore(bool ready)
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        rig.Link = RemoteLink.Changing;
        rig.Screen = Reduced;
        rig.OnDelay = ms => { if (ms == 250 && ready) rig.Link = RemoteLink.Connected; };
        await rig.Flow.DisplayChangedAsync();
        Assert.AreEqual(ready ? 1 : 0, rig.Restores);
    }

    /// <summary>被动观察、保留当前连接和串流恢复失败都不能改动主屏。</summary>
    [TestMethod]
    [DataRow("主桌面")]
    [DataRow("稍后处理")]
    [DataRow("恢复失败")]
    [DataRow("相同尺寸")]
    [DataRow("未连接主屏")]
    public async Task OnlyConfirmedHandoffArmsRestoration(string situation)
    {
        var rig = new Fixture();
        switch (situation)
        {
            case "主桌面": rig.Current = Parent; break;
            case "稍后处理": rig.Choice = false; break;
            case "恢复失败": rig.Reject = true; break;
            case "相同尺寸": rig.Screen = Reduced; break;
            case "未连接主屏": rig.Screen = null; break;
        }
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target);
        rig.Screen = Reduced;
        await rig.Flow.DisplayChangedAsync();
        Assert.AreEqual(0, rig.Restores);
    }

    /// <summary>主动换屏、调整画质或桌面归属变化后，即使后来再次出现相同分辨率，也不能沿用旧快照。</summary>
    [TestMethod]
    [DataRow("切换主屏")]
    [DataRow("更换显示器")]
    [DataRow("旋转")]
    [DataRow("其他分辨率")]
    [DataRow("更换子会话")]
    [DataRow("串流重启")]
    [DataRow("取消")]
    [DataRow("超时")]
    [DataRow("断开屏幕")]
    public async Task DisplayChangeRequiresSameTargetAndMode(string situation)
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(RemoteCheck.Monitor, Target, true);
        rig.Screen = Reduced;
        switch (situation)
        {
            case "切换主屏": rig.Screen = Reduced with { Device = "DISPLAY2" }; break;
            case "更换显示器": rig.Screen = Reduced with { Monitor = "monitor-b" }; break;
            case "旋转": rig.Screen = Reduced with { Orientation = 2 }; break;
            case "其他分辨率": rig.Screen = Reduced with { Pixels = new(1600, 900) }; break;
            case "更换子会话": rig.Link = RemoteLink.Invalid; break;
            case "串流重启": rig.Current = Parent with { Created = Parent.Created + 1 }; break;
            case "取消": rig.Flow.Cancel(); break;
            case "超时": rig.Now += 120_000; break;
            case "断开屏幕": rig.Screen = null; break;
        }
        await rig.Flow.DisplayChangedAsync();
        rig.Current = Parent;
        rig.Link = RemoteLink.Connected;
        rig.Screen = Reduced;
        await rig.Flow.DisplayChangedAsync();
        Assert.AreEqual(0, rig.Restores);
    }

    /// <summary>正在复查时重复通知只查询一次。等 UU 查询返回时用户已经取消或换屏，则放弃这次还原。</summary>
    [TestMethod]
    [DataRow("取消")]
    [DataRow("换屏")]
    [DataRow("未变化")]
    public async Task RecheckAfterAsyncStreamInspection(string situation)
    {
        var rig = new Fixture();
        await rig.Flow.RunAsync(RemoteCheck.Manual, Target);
        var pending = new TaskCompletionSource<RemoteStream?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        rig.Read = () => { reads++; return pending.Task; };
        rig.Screen = Reduced;
        var checking = rig.Flow.DisplayChangedAsync();
        await rig.Flow.DisplayChangedAsync();
        Assert.AreEqual(1, reads);
        if (situation == "取消") rig.Flow.Cancel();
        if (situation == "换屏") rig.Screen = Reduced with { Monitor = "monitor-b" };
        pending.SetResult(Parent);
        await checking;
        Assert.AreEqual(situation == "未变化" ? 1 : 0, rig.Restores);
    }

    /// <summary>系统拒绝显示模式时写入警告，保留 RDP 连接，接下来也不反复调整。</summary>
    [TestMethod]
    public async Task DriverFailureIsReportedOnce()
    {
        var rig = new Fixture { RejectDisplay = true };
        await rig.Flow.RunAsync(RemoteCheck.Manual, Target);
        rig.Screen = Reduced;
        await rig.Flow.DisplayChangedAsync();
        await rig.Flow.DisplayChangedAsync();
        Assert.HasCount(1, rig.Warnings);
        Assert.AreEqual(1, rig.Restores);
        Assert.AreEqual(RemoteLink.Connected, rig.Link);
    }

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
        Assert.IsFalse(RemotePublisher.IsTrusted(typeof(RemoteControlTests).Assembly.Location, RemotePublisher.Uu));
        Assert.IsFalse(RemotePublisher.IsTrusted(typeof(RemoteControlTests).Assembly.Location, RemotePublisher.ToDesk));
    }

    /// <summary>升级后沿用偏好。首次使用或损坏配置时默认关闭，重新开启需要单独授权自动恢复。</summary>
    [TestMethod]
    public void PreferencesKeepAutomaticRecoveryOptIn()
    {
        string key = $@"Software\Sidetto.Tests\{Guid.NewGuid():N}";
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
    private sealed class Fixture : IRemoteControlProvider, IRemoteControlHost, IPrimaryDisplay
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
        internal PrimaryDisplayMode? Screen = Original;
        internal int Restores;
        internal long Now;
        internal bool RejectDisplay;

        /// <summary>模拟本次 RDP 请求的子会话分辨率。</summary>
        public Size ChildResolution => Reduced.Pixels;

        /// <summary>注入可立即完成的等待函数，避免实际等待登录和超时。</summary>
        internal Fixture() => Flow = new(this, this, Delay, this, () => Now, new Phone(this));

        /// <summary>ToDesk 只返回远控进程，不提供结束串流的操作。</summary>
        private sealed class Phone(Fixture fixture) : IRemoteStreamObserver
        {
            /// <summary>模拟手机连接或退出后，服务子进程在两个桌面之间的变化。</summary>
            public Task<RemoteStream?> InspectAsync(CancellationToken token) => Task.FromResult(fixture.Current);
        }

        /// <summary>模拟主桌面读取，测试不得访问实际显示器。</summary>
        PrimaryDisplayMode? IPrimaryDisplay.Read(SessionId parent) => parent == Target.Parent ? Screen : null;

        /// <summary>只在内存中记录显示模式的切换，识别目标变化以及重复请求。</summary>
        public bool Restore(SessionId parent, PrimaryDisplayMode current, PrimaryDisplayMode original)
        {
            Restores++;
            if (RejectDisplay || parent != Target.Parent || Screen != current) return false;
            Screen = original;
            return true;
        }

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
        public bool? ConfirmRecovery(bool manual)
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
