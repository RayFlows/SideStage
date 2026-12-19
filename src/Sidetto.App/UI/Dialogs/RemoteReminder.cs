/*
 * 文件职责：在主桌面显示一次 UU 恢复提醒，保留主窗的操作和后台检查。
 * 只有用户点击立即恢复时才提交请求。超时、关闭和稍后处理都保留当前连接。
 */
namespace Sidetto.App;

internal sealed class RemoteReminder : PaperDialog
{
    private readonly System.Windows.Forms.Timer _idle = new() { Interval = 1000 };
    private readonly CheckBox _hide = new() { Text = "不再提示", AutoSize = true, FlatStyle = FlatStyle.Flat,
        Margin = new Padding(0, 12, 0, 0), Cursor = Cursors.Hand };
    private int _seconds;
    internal bool Restore { get; private set; }
    internal bool Suppress => _hide.Checked;

    /// <summary>让主窗口保持可用，键盘焦点仍交给原来正在操作的程序。</summary>
    internal RemoteReminder() : base(Program.DisplayName, "将 UU 远程切回主桌面？",
        "UU 远程的串流位于子会话。恢复时，UU 远程会短暂断开，正在运行的脚本可能暂停。\r\n\r\n" +
        "您也可以稍后在「远程连接与主桌面」里恢复。")
    {
        StartPosition = FormStartPosition.Manual;
        AddOptions(_hide);
        AddAction("立即恢复", DialogResult.None, true).Click += (_, _) => { Restore = true; Close(); };
        var later = AddAction("稍后处理", DialogResult.None);
        later.Click += (_, _) => Close();
        AcceptButton = CancelButton = later;
        ActiveControl = later;
        _idle.Tick += (_, _) =>
        {
            if (Bounds.Contains(MousePosition) || ContainsFocus) _seconds = 0;
            else if (++_seconds >= 15) Close();
        };
        Disposed += (_, _) => _idle.Dispose();
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>按主窗居中，外展侧页和其他屏幕的工作区不参与计算。</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (Owner is { } host)
            Location = new Point(host.Left + (host.Width - Width) / 2, host.Top + (host.Height - Height) / 2);
        _idle.Start();
    }
}
