/*
 * 文件职责：为侧栏和经典窗口提供相同的密码填写说明、账户锁定提醒和按需打开的帮助。
 * 操作边界：只解释登录方式和密码重置入口。用户主动点微软链接时才打开浏览器，不传递表单内容。
 */
using System.ComponentModel;
using System.Diagnostics;

namespace SideStage.App;

internal sealed class CredentialPasswordHelp : PaperDialog
{
    internal const string PasswordHint = "请填写 Windows 账户密码，不要填写 PIN。";
    internal const string LockoutWarning = "每次保存都会验证一次。连续输错可能会锁定账户，请先确认密码，避免反复尝试。";
    private const string HelpTitle = "怎么区分 PIN 和密码？忘了密码怎么办？";
    private const string ResetUrl = "https://account.live.com/password/reset";

    /// <summary>先介绍如何查看当前登录方式，再按账户类型列出密码来源和忘记密码时的操作。</summary>
    internal CredentialPasswordHelp()
        : base("登录凭据", "我平时用的是 PIN 还是密码？",
            "在电脑前按 Win + L 锁屏，进入登录界面。如果您正在远程操作或不方便解锁，可以等下次登录时再看。\n\n" +
            "先看您平时用的输入框。提示「PIN」时，您用的是这台电脑的 PIN。提示「密码」时，您用的就是这里要填的账户密码。点「登录选项」可以切换登录方式。没有这个按钮时，也请以输入框的提示为准。", width: 448)
    {
        var guide = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            ColumnCount = 1, Margin = Padding.Empty,
        };
        guide.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddSection(guide, "去哪里找账户密码？",
            "在 Windows「设置 → 账户 → 你的信息」里查看账户类型。Windows 不显示原密码，忘记了可以按下面的方法重置。");
        AddSection(guide, "本地账户",
            "填写您为这台电脑上的账户设置的密码。如果忘了，在登录界面选择「密码」，点输入框旁的箭头，再点「确定」和「重置密码」，回答之前设置的安全问题。");
        AddSection(guide, "Microsoft 账户",
            "填写登录这台电脑所用的 Microsoft 账户密码。如果忘了，可以去微软官网验证身份并重置。");
        var reset = MakeLink("前往微软官网重置密码", Font);
        reset.LinkClicked += OpenResetPage;
        guide.Controls.Add(reset);
        AddSection(guide, "工作或学校账户", "填写单位或学校的账户密码。如果忘了，请联系管理员。");
        AddOptions(guide);
        var close = AddAction("知道了", DialogResult.OK, accent: true);
        AcceptButton = CancelButton = close;
        ActiveControl = close;
    }

    /// <summary>用同一列布局各段标题和正文，让长句沿弹窗的可用宽度换行。</summary>
    private static void AddSection(TableLayoutPanel guide, string title, string text)
    {
        guide.Controls.Add(new Label { Text = title, AutoSize = true, Dock = DockStyle.Top,
            ForeColor = PaperFieldSurface.Brass, Margin = new Padding(0, 12, 0, 3) });
        guide.Controls.Add(new Label { Text = text, AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty });
    }

    /// <summary>创建可通过键盘激活的帮助入口，沿用侧栏里可操作文字的颜色。</summary>
    private static LinkLabel MakeLink(string text, Font font) => new()
    {
        Text = text, Font = font, AutoSize = true, Anchor = AnchorStyles.Left,
        LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = PaperFieldSurface.EditableInk,
        ActiveLinkColor = PaperFieldSurface.Brass, Margin = new Padding(0, 4, 0, 0),
    };

    /// <summary>打开说明只需所属窗口，不读取或提交当前输入。</summary>
    internal static LinkLabel CreateLink(Font font)
    {
        var link = MakeLink(HelpTitle, font);
        link.LinkClicked += (_, _) =>
        {
            using var help = new CredentialPasswordHelp();
            help.ShowDialog(FindDialogOwner(link));
        };
        return link;
    }

    /// <summary>打开微软的固定重置页面。默认浏览器不可用时给出系统内的操作路径。</summary>
    private void OpenResetPage(object? sender, LinkLabelLinkClickedEventArgs e)
    {
        try { using var browser = Process.Start(new ProcessStartInfo(ResetUrl) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Tell(this, "无法打开浏览器", "请在 Windows 登录界面选择「密码」，再点「我忘记了密码」。");
        }
    }
}
