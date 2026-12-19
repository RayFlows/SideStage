/*
 * 文件名称：ParchmentPreviewForm.Close.cs
 * 文件职责：统一窗口关闭键、Alt+F4 与任务栏关闭命令的确认流程。
 * 操作边界：用户确认前保留当前连接。只有本次连接已绑定且 Windows 仍可核验的子会话才可注销。
 * 失败处理：注销失败或目标变化时保留窗口并记录错误，供用户处置。
 */
using Sidetto.Core.Sessions;
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.App;

internal sealed partial class ParchmentPreviewForm
{
    private bool _confirmingClose;

    /// <summary>处理用户关闭窗口的请求。暂停状态轮询，防止确认期间自动重连改变目标。</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || e.CloseReason != CloseReason.UserClosing) return;
        if (_changingStartupItems)
        {
            e.Cancel = true;
            AppendLog("正在处理子会话启动项，完成后即可关闭窗口。");
            return;
        }
        // 独立更新路径已经等到 ActiveX 断开；绝不能再转入下面的注销确认。
        if (_exitingForUpdate) return;
        if (_preparingUpdate) { e.Cancel = true; return; }
        if (_confirmingClose) { e.Cancel = true; return; }
        _confirmingClose = true;
        _recovery.Cancel();
        try
        {
            e.Cancel = !PreviewClose.Confirm(ReadCloseState, AskClose, _sessionTerminator.LogoffCurrentChildSession, AskKeepChild);
            if (!e.Cancel)
            {
                CancelRemoteControl();
                _audioReconnect.Cancel();
            }
        }
        catch (Exception ex) when (IsDisplayable(ex))
        {
            e.Cancel = true;
            ShowError("关闭窗口失败", ex);
        }
        finally { _confirmingClose = false; }
    }

    /// <summary>读取此窗口的连接状态和绑定目标，检查子会话仍归属于当前主桌面。</summary>
    private (bool Active, SessionId? Target) ReadCloseState()
    {
        var control = _previewPanel.PreviewControl;
        var state = control.GetConnectionState();
        if (state == RdpPreviewConnectionState.Disconnected && !_audioReconnect.Active)
            return (false, _centerCard?.Visible == true ? ReadBackgroundChild() : null);
        if (state == RdpPreviewConnectionState.Connected && control.VerifiedConnectionTarget == null)
        {
            try { control.VerifyConnectedChildSession(); }
            catch (InvalidOperationException) { control.CanPresentChildSignIn(); }
        }
        if (control.VerifiedConnectionTarget is not { } bound) return (true, null);
        var child = _sessionInspector.TryGetChildSession();
        return (true, SessionStatus.MatchesChild(child, bound, _sessionInspector.GetCurrentSession) ? bound : null);
    }

    /// <summary>关窗时重新读取，避免两次轮询之间子会话已注销或新建。查询失败时仍可退出首页。</summary>
    private SessionId? ReadBackgroundChild()
    {
        try
        {
            var child = _sessionInspector.TryGetChildSession();
            return child == null ? null : SessionStatus.ExistingChildId(child, _sessionInspector.GetCurrentSession().Id);
        }
        catch (Exception ex) when (IsDisplayable(ex))
        {
            AppendLog($"关闭窗口时无法确认子会话状态。{ex.Message}", LogLevel.Warning);
            return null;
        }
    }

    /// <summary>从环境检查页退出只关闭本窗口，保留子会话和其中的程序。</summary>
    private bool AskKeepChild(SessionId child) =>
        PaperDialog.Confirm(this, $"子会话 {child.Value} 尚未注销",
            $"关闭窗口后，子会话和其中的程序会保留在后台。\r\n下次打开 {Program.DisplayName} 时，点击「重新连接」即可返回。",
            "仅关闭窗口");

    /// <summary>默认选择取消，告知用户注销的确切目标和未保存工作的后果。</summary>
    private bool AskClose(SessionId? target)
    {
        string message = target is { } id
            ? $"注销子会话 {id.Value} 并关闭窗口？\r\n\r\n子会话中的程序将全部结束，未保存的工作会丢失。"
            : "当前连接尚无可核验的注销目标。仅断开连接并关闭窗口，保留子会话？";
        return PaperDialog.Confirm(this, $"关闭 {Program.DisplayName}", message, target.HasValue ? "注销并关闭" : "断开并关闭");
    }
}
