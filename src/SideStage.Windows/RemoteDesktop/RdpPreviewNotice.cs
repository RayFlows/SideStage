/*
 * 文件职责：描述本机 RDP 控件实际报告的连接事件，供宿主展示进度或记录诊断。
 * 数据边界：仅携带事件类型和原始数值。账户、凭据和用户输入均不属于事件数据。
 */
namespace SideStage.Windows.RemoteDesktop;

/// <summary>一次 ActiveX 事件。登录通知、断开和致命错误各自使用独立的 Windows 代码表。</summary>
public readonly record struct RdpPreviewNotice(RdpPreviewEvent Kind, int Code = 0);

/// <summary>按来源区分传输、Windows 登录和连接终止，子会话桌面就绪仍由 WTS 单独核验。</summary>
public enum RdpPreviewEvent
{
    /// <summary>控件开始连接本机 RDP 服务。</summary>
    Connecting,
    /// <summary>RDP 传输连接已建立。</summary>
    Connected,
    /// <summary>Windows 发出登录提示、进度或错误，附原始通知码。</summary>
    LogonNotice,
    /// <summary>Windows 已完成本次登录。</summary>
    LoginComplete,
    /// <summary>控件确认断开，附断开原因码。</summary>
    Disconnected,
    /// <summary>控件报告致命错误，附错误码。</summary>
    FatalError
}
