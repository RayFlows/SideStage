/*
 * 文件职责：在交接安装前取消自动重连，等待本次预览真正断开。
 * 操作边界：取消或超时都必须阻止交接；没有注销子会话的入口。
 */
namespace SideStage.App;

/// <summary>控制更新退出前的断开顺序，保留仍在运行的子会话。</summary>
internal static class UpdateDisconnect
{
    /// <summary>停止音频自动重连，仅请求 ActiveX 断开并等待其确认；不调用任何会话终止接口。</summary>
    internal static async Task WaitAsync(Func<bool> cancelReconnect, Func<bool> connected,
        Action disconnect, CancellationToken lifetime)
    {
        lifetime.ThrowIfCancellationRequested();
        bool alreadyRequested = cancelReconnect();
        if (!alreadyRequested && connected()) disconnect();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        while (connected())
            await Task.Delay(100, timeout.Token);
    }
}
