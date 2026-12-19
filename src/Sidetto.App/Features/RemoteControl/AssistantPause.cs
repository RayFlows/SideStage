/*
 * 文件职责：记录本次子会话暂停自动恢复的时间。主程序和助手使用相同的选项和剩余时间。
 */
namespace Sidetto.App;

internal sealed class AssistantPause
{
    private static readonly (AssistantAction Action, string Text)[] Choices =
    [
        (AssistantAction.Resume, "正常运行"),
        (AssistantAction.Pause15, "暂停 15 分钟"),
        (AssistantAction.Pause30, "暂停 30 分钟"),
        (AssistantAction.Pause60, "暂停 1 小时"),
        (AssistantAction.PauseSession, "暂停至注销"),
    ];
    private long _until;
    private AssistantAction _action = AssistantAction.Resume;
    internal bool Paused => _action != AssistantAction.Resume;
    internal AssistantAction Action => _action;

    /// <summary>按经过的时间计算剩余分钟数，注销前暂停不设倒计时。</summary>
    internal string Describe(long now) => _action switch
    {
        AssistantAction.Resume => "",
        AssistantAction.PauseSession => "自动恢复已暂停至本次子会话注销。",
        _ => $"自动恢复已暂停，剩余 {Math.Max(1, (long)Math.Ceiling((_until - now) / 60000d))} 分钟。"
    };

    /// <summary>到期时保留当前远控，下一次远控连接恢复自动处理。</summary>
    internal bool Expire(long now)
    {
        if (!Paused || now < _until) return false;
        Set(AssistantAction.Resume, now);
        return true;
    }

    /// <summary>只接受下拉框列出的时长，不修改两款远控的长期设置。</summary>
    internal void Set(AssistantAction choice, long now)
    {
        _until = choice switch
        {
            AssistantAction.Resume => 0,
            AssistantAction.Pause15 => now + 900000,
            AssistantAction.Pause30 => now + 1800000,
            AssistantAction.Pause60 => now + 3600000,
            AssistantAction.PauseSession => long.MaxValue,
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };
        _action = choice;
    }

    /// <summary>列表仅在用户确认后提交，状态同步时设置选中项不会再次提交。</summary>
    internal static void Fill(PaperComboBox box, Action<AssistantAction> changed)
    {
        box.Items.AddRange(Choices.Select(choice => choice.Text).ToArray());
        box.SelectionChangeCommitted += (_, _) =>
        {
            if (box.SelectedIndex >= 0) changed(Choices[box.SelectedIndex].Action);
        };
        box.SelectedIndex = 0;
    }

    /// <summary>用户展开选项期间保留当前浏览的位置。</summary>
    internal static void Select(PaperComboBox box, AssistantAction current)
    {
        if (!box.DroppedDown) box.SelectedIndex = Array.FindIndex(Choices, choice => choice.Action == current);
    }
}
