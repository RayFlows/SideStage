/*
 * 文件职责：纸面只读正文。保留键盘和鼠标选区，滚动操作交给 PaperTextFrame。
 * 输入边界：纯文本内容不识别链接，不显示插入光标。
 */
using System.Runtime.InteropServices;

namespace SideStage.App;

internal class PaperTextView : RichTextBox
{
    /// <summary>建立只读查看器，右键菜单使用与 Ctrl+C 相同的原生复制操作。</summary>
    internal PaperTextView()
    {
        ReadOnly = true;
        HideSelection = false;
        WordWrap = true;
        DetectUrls = false;
        ScrollBars = RichTextBoxScrollBars.None;
        var menu = new ContextMenuStrip();
        var copy = menu.Items.Add("复制", null, (_, _) => Copy());
        menu.Opening += (_, _) => copy.Enabled = SelectionLength > 0;
        ContextMenuStrip = menu;
    }

    /// <summary>RichEdit 在获取焦点和单击定位时会重新显示光标。</summary>
    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg is 0x0007 or 0x0202 && Focused) HideCaret(message.HWnd);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ContextMenuStrip?.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern bool HideCaret(nint window);
}
