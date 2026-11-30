/*
 * 文件职责：将 IMsTscAxEvents 的连接通知转换为两种预览界面共用的本地活动日志。
 * 分级规则：按事件类型解释代码。Windows 登录进度可能为负数，未知通知保留原码供排查。
 */
using SideStage.Windows.RemoteDesktop;
using static SideStage.App.ParchmentPreviewForm.LogLevel;

namespace SideStage.App;

internal static class RdpActivityLog
{
    /// <summary>区分传输已连接、Windows 登录完成和终止原因，只解释微软为对应事件定义的值。</summary>
    internal static (string Message, ParchmentPreviewForm.LogLevel Level) Describe(RdpPreviewNotice notice) =>
        notice.Kind switch
        {
            RdpPreviewEvent.Connecting => ("RDP 正在建立本机连接。", Info),
            RdpPreviewEvent.Connected => ("RDP 连接已建立，等待 Windows 登录结果。", Info),
            RdpPreviewEvent.LoginComplete => ("RDP 已确认 Windows 登录完成。", Info),
            RdpPreviewEvent.LogonNotice => DescribeLogon(notice.Code),
            RdpPreviewEvent.Disconnected => notice.Code switch
            {
                1 => ("RDP 已确认本地断开（原因码 1）。", Info),
                2 => ("RDP 已确认远端用户断开连接（原因码 2）。", Info),
                3 => ("RDP 服务端已关闭连接（原因码 3）。", Info),
                264 => ("建立 RDP 连接超时（原因码 264）。", Error),
                2055 => ("RDP 因登录失败而断开（原因码 2055）。", Error),
                8455 => ("Windows 要求手动输入凭据，RDP 已断开（原因码 8455）。", Error),
                _ => ($"RDP 连接已断开（原因码 {notice.Code}）。", Warning),
            },
            RdpPreviewEvent.FatalError => ($"RDP 控件报告致命错误（错误码 {notice.Code}）。", Error),
            _ => ($"收到未识别的 RDP 事件（{notice.Kind}，代码 {notice.Code}）。", Warning),
        };

    /// <summary>按 OnLogonError 的定义区分登录进度、可交互的失败和未列出的通知，保留原码以便核对。</summary>
    private static (string, ParchmentPreviewForm.LogLevel) DescribeLogon(int code)
    {
        var (message, level) = code switch
        {
            -2 => ("Windows 正在继续登录", Info),
            -3 => ("Windows 正在结束本次登录流程", Info),
            -4 => ("Windows 正在显示重新连接选项", Info),
            -5 => ("Windows 正在提示会话冲突", Warning),
            -6 or -1 => ("Windows 报告登录权限不足", Warning),
            -7 => ("Windows 提示断开请求被拒绝", Warning),
            0 or unchecked((int)0xC000006D) => ("Windows 未接受登录凭据，请检查用户名和密码", Warning),
            1 or unchecked((int)0xC0000224) => ("Windows 要求更改密码后再登录", Warning),
            unchecked((int)0xC000006E) => ("Windows 账户限制阻止了登录", Warning),
            2 => ("Windows 遇到登录问题，已显示登录界面", Warning),
            3 => ("请查看 Windows 登录界面中的提示", Warning),
            _ => ("收到 Windows 登录通知", Info),
        };
        return ($"{message}（登录通知码 {code}）。", level);
    }
}
