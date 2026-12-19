/*
 * 文件职责：让标题栏和预览区共用当前操作的进度。只有需要临时断开并连回的操作才提供重连说明。
 */
namespace Sidetto.App;

internal readonly record struct PreviewProgress(string Status, string? ReconnectDetail = null)
{
    internal static PreviewProgress SwitchAudio => new("正在切换子会话声音", "1 / 2　暂时断开连接，已打开的程序会保留。");
    internal static PreviewProgress ApplyAudio => new("正在重新连接子会话", "2 / 2　正在应用新的声音设置。");
    internal static PreviewProgress RestoreUu => new("正在将 UU 远程切回主桌面", "2 / 3　UU 远程会短暂断开，稍后将自动重连子会话。");
    internal static PreviewProgress RestoreToDesk => new("正在等待 ToDesk 切回主桌面", "2 / 3　稍后将自动重连子会话，已打开的程序会保留。");

    /// <summary>临时断开前先说明这次重连由哪款远控引起。</summary>
    internal static PreviewProgress PrepareRemote(string app) =>
        new("正在准备重连", $"1 / 3　暂时断开子会话，让 {app} 切回主桌面。");

    /// <summary>远控切换超时也会连回子会话，只有确认主桌面上的新串流后才提示成功。</summary>
    internal static PreviewProgress ResumeRemote(string app, bool confirmed) =>
        new("正在重新连接子会话", confirmed ? $"3 / 3　{app} 已切回主桌面。" : $"3 / 3　未能确认 {app} 是否已切回主桌面。");
}
