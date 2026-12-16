/*
 * 文件职责：在受控的消息队列中复现快捷键换绑、鼠标快速切换与代理迟到回调。
 * 隔离边界：不创建子会话，不注册真实热键，不改变本机指针或发送输入。
 */
using SideStage.Core.Sessions;

namespace SideStage.App.Tests;

/// <summary>验证两个输入模块各自拥有、取消并释放自己的异步订阅。</summary>
[TestClass]
public sealed class PreviewInputLifecycleTests
{
    private readonly UiQueue _ui = new();
    private SynchronizationContext? _original;

    /// <summary>安装可按需派发回调的测试队列，模拟窗口消息延迟。</summary>
    [TestInitialize]
    public void SetUp()
    {
        _original = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_ui);
    }

    /// <summary>恢复测试运行器自己的同步上下文。</summary>
    [TestCleanup]
    public void TearDown() => SynchronizationContext.SetSynchronizationContext(_original);

    /// <summary>旧会话已排队的按键和就绪回执，即便按键组合相同也不能作用于新会话。</summary>
    [TestMethod]
    public void QueuedShortcutDoesNotCrossConnections()
    {
        var listeners = new List<(Action Press, Action Ready, CancellationToken Token)>();
        var binding = new ChildShortcutBinding((_, keys, press, ready, token) =>
        {
            listeners.Add((() => press(keys[0]), () => ready(keys), token));
            return Task.Delay(Timeout.Infinite, token);
        });
        int presses = 0;
        binding.Pressed += _ => presses++;
        binding.Sync(new SessionId(2), Keys.F6);
        binding.Sync(new SessionId(2), Keys.F6);
        Assert.HasCount(1, listeners);
        listeners[0].Ready();
        listeners[0].Press();
        binding.Sync(new SessionId(3), Keys.F6);
        Assert.IsTrue(listeners[0].Token.IsCancellationRequested);
        _ui.Drain();
        Assert.IsEmpty(binding.Registered);
        Assert.AreEqual(0, presses);

        listeners[1].Ready();
        listeners[1].Press();
        _ui.Drain();
        Assert.AreEqual(Keys.F6, binding.Registered.Single());
        Assert.AreEqual(1, presses);
        binding.Sync(new SessionId(3), Keys.F7);
        listeners[2].Ready();
        _ui.Drain();
        Assert.AreEqual(Keys.F7, binding.Registered.Single());
        binding.Sync(null, Keys.F7);
        _ui.Drain();
        Assert.IsEmpty(binding.Registered);
        Assert.IsTrue(listeners.All(listener => listener.Token.IsCancellationRequested));
        Assert.IsNull(binding.Error);
    }

    /// <summary>同一订阅只有一个组合冲突时，另外两个仍按各自键值送达。未注册的信号直接丢弃。</summary>
    [TestMethod]
    public void PartialRegistrationKeepsAvailableChords()
    {
        var received = new List<Keys>();
        var binding = new ChildShortcutBinding((_, keys, press, ready, token) =>
        {
            ready([keys[0], keys[2]]);
            foreach (Keys key in keys) press(key);
            return Task.Delay(Timeout.Infinite, token);
        });
        binding.Pressed += received.Add;
        binding.Sync(new SessionId(2), Keys.F6, Keys.F7, Keys.F8);
        _ui.Drain();
        CollectionAssert.AreEqual(new[] { Keys.F6, Keys.F8 }, received);
        Assert.Contains("F7", binding.Error!);
        binding.Stop();
    }

    /// <summary>重复轮询不能反复注册已失败的组合，清空或换键后才允许下一次尝试。</summary>
    [TestMethod]
    public void ShortcutFailureIsReportedOncePerBinding()
    {
        int attempts = 0;
        var binding = new ChildShortcutBinding((_, _, _, _, _) =>
        {
            attempts++;
            return Task.FromException(new InvalidOperationException("组合冲突"));
        });
        binding.Sync(new SessionId(2), Keys.F6);
        binding.Sync(new SessionId(2), Keys.F6);
        Assert.AreEqual(1, attempts);
        Assert.Contains("组合冲突", binding.Error!);
        binding.Sync(new SessionId(2), Keys.None);
        Assert.IsNull(binding.Error);
        binding.Sync(new SessionId(2), Keys.F6);
        Assert.AreEqual(2, attempts);
        binding.Stop();
    }

    /// <summary>同一目标重复同步只建一条通道；关闭后旧握手和迟到错误不能影响新代理。</summary>
    [TestMethod]
    public void MouseHandshakeAndCompletionBelongToOneChannel()
    {
        var channels = new List<Channel>();
        var controller = new GameMouseController(_ =>
        {
            var channel = new Channel();
            channels.Add(channel);
            return channel;
        });
        int starts = 0, failures = 0;
        controller.Started += () => starts++;
        controller.Failed += _ => failures++;
        controller.Sync(new SessionId(2));
        controller.Sync(new SessionId(2));
        Assert.HasCount(1, channels);
        controller.Sync(null);
        controller.Sync(new SessionId(2));
        channels[0].Handshake.SetResult();
        _ui.Drain();
        Assert.AreEqual(0, starts);
        channels[1].Handshake.SetResult();
        _ui.Drain();
        Assert.AreEqual(1, starts);
        controller.Sync(new SessionId(3));
        channels[1].End.SetException(new IOException("旧代理已退出"));
        _ui.Drain();
        Assert.AreSame(channels[2], controller.Channel);
        Assert.AreEqual(0, failures);
        channels[2].Handshake.SetException(new IOException("当前握手失败"));
        _ui.Drain();
        Assert.IsNull(controller.Channel);
        Assert.AreEqual(1, failures);
        controller.Stop();
        Assert.IsTrue(channels.All(channel => channel.Disposals == 1));
    }

    /// <summary>通过手动派发将异步通知的先后关系变成确定的测试输入。</summary>
    private sealed class UiQueue : SynchronizationContext
    {
        private readonly Queue<Action> _pending = new();

        /// <summary>暂存代理回调，不立即执行。</summary>
        public override void Post(SendOrPostCallback d, object? state) => _pending.Enqueue(() => d(state));

        /// <summary>按到达顺序执行待处理的全部回调。</summary>
        internal void Drain()
        {
            while (_pending.TryDequeue(out var callback)) callback();
        }
    }

    /// <summary>由用例控制握手与完成信号，禁止接触实际输入设备。</summary>
    private sealed class Channel : IGameMouseChannel
    {
        internal TaskCompletionSource Handshake { get; } = new();
        internal TaskCompletionSource End { get; } = new();
        internal int Disposals { get; private set; }
        public Task Ready => Handshake.Task;
        public Task Completion => End.Task;

        /// <summary>该场景不应取得实际鼠标捕获。</summary>
        public void Capture(Form owner, Control preview) => Assert.Fail("未请求捕获");

        /// <summary>该场景不应收到原始输入。</summary>
        public void Read(nint rawInput) => Assert.Fail("未发送输入");

        /// <summary>该场景不应改变实际光标状态。</summary>
        public void Release() => Assert.Fail("未捕获光标");

        /// <summary>记录释放次数，保留由用例触发迟到回调的能力。</summary>
        public void Dispose() => Disposals++;
    }
}
