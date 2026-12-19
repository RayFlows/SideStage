/*
 * 文件职责：区分本机远控软件的串流实例和 Sidetto 持有的 RDP 连接。
 * 操作边界：提供方只能处理已核验的子会话串流。连接和断开仍由拥有预览控件的窗口执行。
 */
using Sidetto.Core.Sessions;

namespace Sidetto.App;

/// <summary>一次操作绑定的一对桌面，编号均由 Windows 提供。</summary>
internal readonly record struct RemoteTarget(SessionId Parent, SessionId Child);

/// <summary>串流身份包含进程创建时间，避免复用同一编号的新进程继承先前的确认。</summary>
internal sealed record RemoteStream(int ServiceId, int ProcessId, long Created, SessionId Session);

/// <summary>提供方在后台核对本机程序，无法唯一识别时保留现场。</summary>
internal interface IRemoteStreamObserver
{
    /// <summary>返回已核实的串流实例。程序未运行或正在切换时返回空值。</summary>
    Task<RemoteStream?> InspectAsync(CancellationToken token);
}

/// <summary>只有需要重新启动串流的提供方才有这项操作。ToDesk 仅观察进程的变化。</summary>
internal interface IRemoteControlProvider : IRemoteStreamObserver
{
    /// <summary>再次确认子会话已断开，只释放之前核验的那一个串流实例。</summary>
    Task ReleaseAsync(RemoteTarget target, RemoteStream stream, CancellationToken token);
}

/// <summary>只有 Windows 和本窗口都确认了同一个状态，才允许执行下一步。</summary>
internal enum RemoteLink { Changing, Connected, Disconnected, Invalid }

/// <summary>窗口负责在 UI 线程核实连接归属、展示提示和调用现有的连接入口。</summary>
internal interface IRemoteControlHost
{
    /// <summary>读取本次 RDP 连接协商的桌面尺寸，窗口的实际大小和缩放比例与此无关。</summary>
    Size ChildResolution { get; }

    /// <summary>重新查询目标，登录中、交接中或状态未知时不放行自动操作。</summary>
    RemoteLink ReadLink(RemoteTarget target);

    /// <summary>当前窗口可交互时才发出一次确认。暂时无法提示时返回空值。</summary>
    bool? ConfirmRecovery(bool manual);

    /// <summary>断开本窗口核验过的预览，保留子会话。</summary>
    void Disconnect(RemoteTarget target);

    /// <summary>只连接原来的子会话，提交前再从本机读取凭据。</summary>
    void Reconnect(RemoteTarget target);

    /// <summary>记录阶段变化和失败原因，省略进程路径和凭据。</summary>
    void Report(string message, LogLevel level);
}
