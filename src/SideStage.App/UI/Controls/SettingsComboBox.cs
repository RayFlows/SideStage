/*
 * 文件名称：SettingsComboBox.cs
 * 文件职责：统一设置页下拉框的滚轮、预选和确认行为。
 * 交互约定：收起时滚轮滚动页面，展开时允许浏览列表。点击选项或按回车后再应用设置。
 * 读取约定：字段绘制、页面刷新和保存配置都读取 ConfirmedItem，列表高亮由系统管理。
 */
using System.Runtime.InteropServices;

namespace SideStage.App;

/// <summary>主窗口和经典窗口共用的设置下拉框，保留用户上一次确认的选项。</summary>
internal class SettingsComboBox : ComboBox
{
    private const int WmMouseWheel = 0x020A;
    private bool _awaitingConfirmation;

    /// <summary>正在生效的选项。鼠标经过其他行时，原生 SelectedItem 会临时指向高亮行。</summary>
    internal object? ConfirmedItem { get; private set; }

    /// <summary>确认了不同的选项或由窗口回填新值时通知一次，供设置页应用和保存。</summary>
    internal event EventHandler? ConfirmedItemChanged;

    /// <summary>从展开列表开始，方向键和鼠标仅用于浏览，字段仍显示已确认的值。</summary>
    protected override void OnDropDown(EventArgs e)
    {
        _awaitingConfirmation = true;
        base.OnDropDown(e);
    }

    /// <summary>记录原生列表的确认通知，等列表收起后再更新页面，避免自定义尺寸行在点选过程中移动。</summary>
    protected override void OnSelectionChangeCommitted(EventArgs e)
    {
        _awaitingConfirmation = false;
        base.OnSelectionChangeCommitted(e);
    }

    /// <summary>取消时还原方向键移动过的选项。回车确认后若没有新的索引通知，在关闭列表时提交选择。</summary>
    protected override void OnDropDownClosed(EventArgs e)
    {
        if (_awaitingConfirmation)
        {
            SelectedItem = ConfirmedItem;
            _awaitingConfirmation = false;
        }
        else ApplySelection();
        base.OnDropDownClosed(e);
    }

    /// <summary>保留收起时的键盘选择和程序回填，展开期间由列表的确认与关闭通知决定是否生效。</summary>
    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        if (!_awaitingConfirmation && (!IsHandleCreated || !DroppedDown)) ApplySelection();
        base.OnSelectedIndexChanged(e);
    }

    /// <summary>鼠标点击和回车确认的通知顺序不同，同一次选择只通知设置页一次。</summary>
    private void ApplySelection()
    {
        object? selected = SelectedItem;
        if (Equals(ConfirmedItem, selected)) return;
        ConfirmedItem = selected;
        ConfirmedItemChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>在原生组合框处理滚轮之前分流消息，避免误触选项变更事件并应用新的显示设置。</summary>
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmMouseWheel && !DroppedDown)
        {
            // 系统默认窗口过程会沿父窗口逐层传递滚轮，保留滚动增量和屏幕坐标。
            message.Result = DefWindowProcW(message.HWnd, message.Msg, message.WParam, message.LParam);
            return;
        }

        base.WndProc(ref message);
    }

    /// <summary>调用系统默认窗口过程，跳过组合框自身用滚轮切换选项的处理。</summary>
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint DefWindowProcW(nint window, int message, nint wParam, nint lParam);
}
