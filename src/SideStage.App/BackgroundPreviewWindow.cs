/*
 * 文件职责：在已连接的预览转入后台时，提供一个可还原、可关闭的任务栏窗口。
 * Windows 最小化 RDP 宿主时会暂停远端画面。宿主只隐藏，让这个独立窗口承接真正的最小化。
 * 两个窗口在同一 UI 线程上工作。用户关闭任务栏窗口时，仍由宿主完成原有的注销确认。
 */
using System.Runtime.InteropServices;

namespace SideStage.App;

/// <summary>持有后台预览的任务栏入口，沿用宿主的图标、标题和关闭行为。</summary>
internal sealed class BackgroundPreviewWindow : Form
{
    private readonly Form _preview;
    private readonly Action? _onReturn;
    private bool _ready;

    /// <summary>在创建句柄前指定最小化状态，使任务栏入口出现时不会盖住当前桌面。</summary>
    internal BackgroundPreviewWindow(Form preview, Action? onReturn = null)
    {
        _preview = preview;
        _onReturn = onReturn;
        Text = preview.Text;
        Icon = preview.Icon;
        StartPosition = FormStartPosition.Manual;
        Bounds = preview.Bounds;
        WindowState = FormWindowState.Minimized;
    }

    /// <summary>创建独立的任务栏入口后，仅隐藏真实宿主的原生窗口，保留已有 RDP 连接和布局。</summary>
    internal void Park()
    {
        Show();
        ShowWindow(_preview.Handle, 0); // SW_HIDE
        _ready = true;
    }

    /// <summary>任务栏还原或关闭时先显示原来的预览。先清除标志，防止重复窗口消息再次执行。</summary>
    internal void ReturnToPreview(bool close = false, bool maximize = false)
    {
        if (!_ready || _preview.IsDisposed) return;
        _ready = false;
        ShowWindow(_preview.Handle, 5); // SW_SHOW 保留原尺寸及最大化状态。
        if (maximize) _preview.WindowState = FormWindowState.Maximized;
        _preview.Activate();
        Dispose();
        _onReturn?.Invoke();
        if (close) _preview.Close();
    }

    /// <summary>接收任务栏、Alt+Tab 和窗口管理器的还原操作。程序主动释放入口时不会关闭预览。</summary>
    protected override void WndProc(ref Message m)
    {
        const int systemCommand = 0x0112, size = 0x0005, close = 0x0010;
        if (_ready)
        {
            long command = m.WParam.ToInt64() & 0xfff0;
            if (m.Msg == close || (m.Msg == systemCommand && command is 0xf120 or 0xf030 or 0xf060))
            {
                ReturnToPreview(m.Msg == close || command == 0xf060, command == 0xf030);
                return;
            }
            // ShowWindow(SW_RESTORE) 等调用可能跳过 WM_SYSCOMMAND，待系统完成尺寸切换后交回宿主。
            if (m.Msg == size && m.WParam != 1)
                BeginInvoke(() => ReturnToPreview(false));
        }
        base.WndProc(ref m);
    }

    /// <summary>只改变本进程自有宿主的显示状态，RDP ActiveX 及其窗口句柄保持原样。</summary>
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
}
