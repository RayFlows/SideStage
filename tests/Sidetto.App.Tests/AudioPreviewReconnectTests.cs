/*
 * 文件职责：模拟声音切换期间原生控件处理窗口消息的先后顺序。
 * 测试边界：用内存回调代替实际断开请求，全程不使用真实子会话。
 */
namespace Sidetto.App.Tests;

[TestClass]
public sealed class AudioPreviewReconnectTests
{
    /// <summary>断开请求返回前后都允许取消，旧请求返回时不会重新安排连接。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CancelAlwaysWinsOverDisconnect(bool cancelBeforeReturn)
    {
        var audio = new AudioPreviewReconnect();
        audio.ChangeConnected(new(2), () =>
        {
            Assert.AreEqual(PreviewProgress.SwitchAudio, audio.Progress);
            audio.ChangeConnected(new(2), () => throw new AssertFailedException("重复请求断开。"));
            if (cancelBeforeReturn) Assert.IsTrue(audio.Cancel());
            return true;
        });
        if (!cancelBeforeReturn)
        {
            Assert.AreEqual(PreviewProgress.SwitchAudio, audio.Progress);
            Assert.IsTrue(audio.Cancel());
        }
        Assert.IsFalse(audio.Active);
        Assert.IsNull(audio.Progress);
    }

    /// <summary>请求发出时连接已自行断开或原生调用失败，都应立即结束提示。</summary>
    [TestMethod]
    public void NoPendingDisconnectLeavesNoProgress()
    {
        var audio = new AudioPreviewReconnect();
        audio.ChangeConnected(new(2), () => false);
        Assert.IsNull(audio.Progress);
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            audio.ChangeConnected(new(2), () => throw new InvalidOperationException()));
        Assert.IsNull(audio.Progress);
    }
}
