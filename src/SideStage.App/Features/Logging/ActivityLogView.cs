/*
 * 文件名称：ActivityLogView.cs
 * 文件职责：显示只读的分级活动记录，保留原生文本选择、键盘复制与滚动能力。
 * 光标约定：RichEdit 获得焦点后关闭插入光标的显示，选择及复制仍由系统处理。
 */
namespace SideStage.App;

internal sealed class ActivityLogView : PaperTextView
{
    private readonly Queue<int> _entryLengths = new();
    private bool _tailPending;

    /// <summary>按整条记录滚动保留最近的活动。选区随淘汰的字符平移，保留仍可复制的部分。</summary>
    internal void AppendEntry(string line, Color color)
    {
        int start = SelectionStart, length = SelectionLength;
        if (_entryLengths.Count == ActivityLogStore.VisibleEntries)
        {
            int removed = _entryLengths.Dequeue();
            Select(0, removed);
            // 只读 RichEdit 忽略空的 SelectedText，用空的富文本片段替换同一选区。
            SelectedRtf = @"{\rtf1\ansi }";
            int survivingEnd = Math.Max(0, start + length - removed);
            start = Math.Max(0, start - removed);
            length = survivingEnd - start;
        }
        int previous = TextLength;
        Select(previous, 0);
        SelectionColor = color;
        SelectedText = line + "\n";
        // RichEdit 会规范化换行符，必须使用控件实际接受的长度计算下一次淘汰的范围。
        _entryLengths.Enqueue(TextLength - previous);
        ClearUndo();
        if (length > 0) Select(start, length);
        else if (Visible) ScrollToCaret();
        else _tailPending = true;
    }

    /// <summary>折叠侧栏时 RichEdit 的旧滚动位置可能超出重新换行后的正文。等侧栏排好尺寸再显示最新记录。</summary>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible || !_tailPending || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (IsDisposed || !Visible || !_tailPending) return;
            _tailPending = false;
            if (SelectionLength == 0)
            {
                Select(Math.Max(0, TextLength - 1), 0);
                ScrollToCaret();
            }
        });
    }

}
