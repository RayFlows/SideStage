/*
 * 文件职责：在独立的隐藏窗体内验收观看模式的原生输入窗口和快捷键反馈。
 * 测试范围：丢失输入窗口、重新创建、恢复控制、交替连按和透明提示层。仅使用本进程的测试控件。
 * 输出内容：由程序自己的绘制方法生成各状态的提示图案，不采集用户桌面。
 */
using System.Diagnostics;
using Sidetto.Core.Sessions;
using Sidetto.Windows.Platform.Windows;
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.App.FrameCheck;

internal static class ShortcutFeedbackCheck
{
    /// <summary>验证隔离与恢复的目标窗口，并让同一个反馈窗口经历完整的显示和收回周期。</summary>
    internal static int Run(string image)
    {
        using Form host = new() { ClientSize = new Size(600, 320) };
        using var preview = new Panel { Parent = host, Dock = DockStyle.Fill };
        using var unrelated = new Button { Parent = host, Text = "Input Capture Window" };
        _ = unrelated.Handle;
        if (RdpInputWindowControl.SetEnabled(preview.Handle, false) != RdpInputBlockResult.WindowMissing)
            throw new InvalidOperationException("找不到输入窗口时未报告失败。");
        for (int i = 0; i < 2; i++)
        {
            using var receiver = new Button { Text = "Input Capture Window", Parent = preview };
            _ = receiver.Handle;
            if (RdpInputWindowControl.SetEnabled(preview.Handle, false) != RdpInputBlockResult.Applied ||
                !RdpInputWindowControl.IsBlocked(preview.Handle) || !unrelated.Enabled)
                throw new InvalidOperationException("未能单独禁用预览内的输入窗口。");
            if (RdpInputWindowControl.SetEnabled(preview.Handle, true) != RdpInputBlockResult.Applied ||
                RdpInputWindowControl.IsBlocked(preview.Handle))
                throw new InvalidOperationException("恢复控制后输入窗口仍处于禁用状态。");
        }
        RdpInputWindowControl.ClearCache(preview.Handle);
        SaveFaces(image);
        CheckCaption(Path.ChangeExtension(image, "caption.png"));
        using var banner = new ShortcutBanner(host);
        var handle = banner.Handle;
        for (int i = 0; i < 32; i++)
        {
            if (i % 2 == 0) banner.ShowResult("已开启观看模式", ShortcutIcon.Watch);
            else banner.ShowResult("已恢复控制", ShortcutIcon.Control);
            if (handle == 0 || banner.Handle != handle) throw new InvalidOperationException("连按时重建了提示窗口。");
            Pump(10);
        }
        if (!banner.Active || banner.FaceCount != 2)
            throw new InvalidOperationException("连按期间未复用两种反馈图案。");
        Pump(2350);
        if (banner.Active) throw new InvalidOperationException("反馈到期后仍在播放。");
        using var shield = new WatchSurface { Parent = host, Size = Size.Empty };
        _ = shield.Handle;
        shield.Bounds = host.ClientRectangle;
        if (shield.Bounds != host.ClientRectangle)
            throw new InvalidOperationException("从空尺寸恢复时无法覆盖画面。");
        unrelated.BringToFront();
        for (int i = 0; i < 8; i++)
        {
            shield.PlaceAbove(preview);
            if (host.Controls.GetChildIndex(unrelated) >= host.Controls.GetChildIndex(shield) ||
                host.Controls.GetChildIndex(shield) >= host.Controls.GetChildIndex(preview))
                throw new InvalidOperationException("接收层没有保持在设置和预览之间。");
        }
        Console.WriteLine("输入窗口禁用、恢复、重建以及同一提示层连续切换 32 次通过。");
        return 0;
    }

    /// <summary>在独立窗体上对照同一连接的两种标题，使用正式窗口的字体、图标与状态文案。</summary>
    private static void CheckCaption(string image)
    {
        string id = Guid.NewGuid().ToString("N");
        string path = $@"Software\Sidetto.FrameCheck\{id}";
        try
        {
            using var window = new ParchmentPreviewForm(new WindowsChildSessionCredentialStore(id),
                Path.Combine(Path.GetTempPath(), "Sidetto.FrameCheck", id), pollSessions: false,
                sessionInspector: new Program.FirstUseSessions(), settingsKey: path);
            window.UpdateHeaderStatus(RdpPreviewConnectionState.Connected, new SessionId(2));
            foreach (string name in new[] { "最小化", "最大化", "关闭" })
                SettingsInteractionCheck.CheckCaptionHover(window.Controls.OfType<Button>().Single(b => b.AccessibleName == name));
            int height = window.LogicalToDeviceUnits(30);
            using var output = new Bitmap(window.LogicalToDeviceUnits(420), height * 3);
            using var graphics = Graphics.FromImage(output);
            Color background = Color.FromArgb(73, 55, 42);
            graphics.Clear(background);
            int inset = window.LogicalToDeviceUnits(12);
            for (int i = 0; i < 3; i++)
            {
                int width = i == 2 ? window.LogicalToDeviceUnits(212) : output.Width - 2 * inset;
                window.PaintCaption(graphics, new Rectangle(inset, height * i, width, height), i > 0);
            }
            output.Save(image, System.Drawing.Imaging.ImageFormat.Png);
            // 两行连接标题应逐像素相同，新增的眼睛和文字都位于完整标题的右侧。
            var original = CaptionInk(output, 0, height, background);
            var watching = CaptionInk(output, 1, height, background);
            var narrow = CaptionInk(output, 2, height, background);
            if (!watching.Take(original.Length).SequenceEqual(original))
                throw new InvalidOperationException("进入观看模式后连接标题被提前截断。");
            var badge = watching.Skip(original.Length).ToArray();
            if (badge.Length < window.LogicalToDeviceUnits(60) || !narrow.TakeLast(badge.Length).SequenceEqual(badge))
                throw new InvalidOperationException("观看标记未完整显示，或宽度受限时标记发生了变化。");
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(path, false); }
    }

    /// <summary>逐列记录实际绘制的像素数，裁掉行尾空白以便比较不同位置的观看标记。</summary>
    private static int[] CaptionInk(Bitmap image, int row, int height, Color background)
    {
        int[] ink = new int[image.Width];
        int end = 0;
        for (int x = 0; x < image.Width; x++)
        for (int y = row * height; y < (row + 1) * height; y++)
        {
            if (image.GetPixel(x, y).ToArgb() == background.ToArgb()) continue;
            ink[x]++;
            end = x + 1;
        }
        return ink[..end];
    }

    /// <summary>处理本进程的绘制和定时消息，等待真实时钟推进。</summary>
    private static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(3); } while (clock.ElapsedMilliseconds < milliseconds);
    }

    /// <summary>分别以 100% 和 200% 绘制各类反馈，检查字形、间距、图标和圆角边缘。</summary>
    private static void SaveFaces(string image)
    {
        string[] messages = ["已开启观看模式", "已恢复控制", "已恢复控制和游戏鼠标", "游戏鼠标已关闭", "请先退出观看模式"];
        using Bitmap output = new(720, 128 * messages.Length);
        using var g = Graphics.FromImage(output);
        g.Clear(Color.FromArgb(128, 162, 176));
        for (int i = 0; i < messages.Length; i++)
        {
            using var small = ShortcutBanner.Draw(messages[i], (ShortcutIcon)i, 96);
            using var large = ShortcutBanner.Draw(messages[i], (ShortcutIcon)i, 192);
            g.DrawImageUnscaled(small, 0, i * 128 + 32);
            g.DrawImageUnscaled(large, 240, i * 128);
        }
        output.Save(image, System.Drawing.Imaging.ImageFormat.Png);
    }
}
