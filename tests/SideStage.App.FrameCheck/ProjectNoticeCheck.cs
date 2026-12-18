/*
 * 文件职责：用本地示例检查公告的短文排版、长文滚动和确认按钮。
 * 验收范围：只绘制测试进程自己的窗口，不访问发布站点和用户的已读记录。
 */
using System.Drawing.Imaging;

namespace SideStage.App.FrameCheck;

internal static class ProjectNoticeCheck
{
    /// <summary>在屏幕外创建真实的模态窗口，分别确认和关闭，检查两种结果能否区分。</summary>
    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);
        var published = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.FromHours(8));
        Check("short", "SideStage 更名为 Sidetto",
            "从 v0.3.0 开始，您可以在开始菜单里搜到 Sidetto。\r\n\r\n" +
            "原来的窗口大小、登录凭据和子会话启动项都会保留，直接更新就可以了。", false);
        Check("long", "关于更新服务迁移的说明",
            "我们准备迁移更新服务。如果您还在使用较早的版本，建议您在迁移前更新一次。\r\n\r\n" +
            "1. 在「高级设置」里点「立即检查更新」，选择您平时使用的下载来源。\r\n\r\n" +
            "2. 如果子会话里还有脚本在运行，可以先下载，等脚本跑完再点「安装并重启」。\r\n\r\n" +
            "3. 更新时会断开连接，子会话和里面打开的程序都会保留。下次点「连接」就可以回到原来的桌面。\r\n\r\n" +
            "如果您已经更新到最新正式版，可以忽略这条公告。", true);
        return 0;

        void Check(string file, string title, string body, bool scroll)
        {
            using var dialog = PaperDialog.ProjectNotice(title, body, published);
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new(-12000, -12000);
            dialog.Shown += (_, _) => dialog.BeginInvoke(() =>
            {
                var layout = (TableLayoutPanel)dialog.Controls[0];
                var button = (PaperCommandButton)dialog.AcceptButton!;
                var content = layout.GetControlFromPosition(0, 1)!;
                if (scroll != (content is PaperTextFrame) || !button.Visible || button.Text != "我知道了" ||
                    content.Bottom > button.Parent!.Top || button.Right > button.Parent.Width ||
                    dialog.Width > dialog.LogicalToDeviceUnits(530))
                    throw new InvalidOperationException("请检查公告的滚动区域和确认按钮。");
                using var shot = new Bitmap(layout.Width, layout.Height);
                layout.DrawToBitmap(shot, new Rectangle(Point.Empty, layout.Size));
                shot.Save(Path.Combine(output, file + ".png"), ImageFormat.Png);
                if (content is PaperTextFrame frame)
                {
                    int initialDpi = dialog.DeviceDpi;
                    foreach (var dpi in new[] { initialDpi, 144, 192, 96 })
                    {
                        if (dialog.DeviceDpi != dpi) HomeDpiCycleCheck.SetDpi(dialog, dpi);
                        if (dpi == 192)
                        {
                            frame.Controls.OfType<PaperTextView>().Single().DeselectAll();
                            using var scaled = new Bitmap(layout.Width, layout.Height);
                            layout.DrawToBitmap(scaled, layout.ClientRectangle);
                            scaled.Save(Path.Combine(output, "long-200.png"), ImageFormat.Png);
                        }
                        CheckScroll(frame, button, dpi);
                    }
                    dialog.Close();
                }
                else button.PerformClick();
            });
            if (dialog.ShowDialog() != (scroll ? DialogResult.Cancel : DialogResult.OK))
                throw new InvalidOperationException("仅确认按钮可以把公告标为已读。");
        }
    }

    /// <summary>从可见的滑块拖到两端。文字选区和复制入口始终保留，整个过程不改系统剪贴板。</summary>
    private static void CheckScroll(PaperTextFrame frame, Button button, int dpi)
    {
        var text = frame.Controls.OfType<PaperTextView>().Single();
        if (frame.DeviceDpi != dpi || text.ScrollBars != RichTextBoxScrollBars.None || !text.ReadOnly ||
            text.ContextMenuStrip?.Items[0].Text != "复制" || frame.Bottom > button.Parent!.Top ||
            text.Right > frame.Width - frame.LogicalToDeviceUnits(PaperScrollThumb.Gutter))
            throw new InvalidOperationException($"{dpi} DPI 下长公告的右侧留白、按钮或复制选项有误。");
        text.Select(0, 4);
        var selected = text.SelectedText;
        int x = frame.Width - frame.LogicalToDeviceUnits(5);
        var start = new Point(x, frame.Padding.Top + 1);
        var end = new Point(x, frame.Height - frame.Padding.Bottom - 2);
        HomeDpiCycleCheck.Drag(frame, start, end);
        int last = text.GetPositionFromCharIndex(text.TextLength - 1).Y;
        if (last < 0 || last + text.Font.Height > text.ClientSize.Height + 1 ||
            text.GetPositionFromCharIndex(0).Y >= 0 || text.SelectedText != selected || selected.Length != 4)
            throw new InvalidOperationException($"{dpi} DPI 下未拖到末行或选区丢失。末行 {last}，字号 {text.Font.Height}，正文高度 {text.ClientSize.Height}。");
        HomeDpiCycleCheck.Drag(frame, end, start);
        if (text.GetPositionFromCharIndex(0).Y < 0 || text.SelectedText != selected || frame.Capture)
            throw new InvalidOperationException($"{dpi} DPI 下未拖回首行或没有释放滑块。");
        Console.WriteLine($"通过 {dpi} DPI 下的长公告拖动、选区和按钮布局。");
    }
}
