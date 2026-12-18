/*
 * 拖动主窗的边和角，核对外展设置页与主窗是否一直显示同一尺寸对应的画面。
 * 只向验收窗口发送鼠标消息，物理指针保持原位。
 */
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SideStage.App.FrameCheck;

internal static partial class SurfaceResizeCheck
{
    internal static int RunWing(ParchmentPreviewForm window, Form back, string? image)
    {
        var work = Screen.FromControl(window).WorkingArea;
        var small = new Rectangle(new(work.Left + 16, work.Top + window.LogicalToDeviceUnits(48)), window.MinimumSize);
        int room = window.LogicalToDeviceUnits(400);
        int dx = Math.Min(256, work.Right - small.Right - room);
        int dy = Math.Min(288, work.Bottom - small.Bottom - 12);
        if (dx < 32 || dy < 32)
            throw new InvalidOperationException("当前工作区放不下外展侧栏和拖动所需的空间。");
        // 避开指针，防止设置行的悬停色改变逐帧比较的结果。
        if (Cursor.Position.X >= small.Right - 32 && Cursor.Position.X < small.Right + dx + room)
            small.X = work.Right - small.Width - dx - room;
        back.Bounds = Rectangle.FromLTRB(work.Left, work.Top, work.Right, small.Bottom + dy + 12);
        window.Bounds = small;
        SendMessage(window.Handle, 0x0112, 0x1200, 0);
        Program.Settle(350);
        var wing = window.OwnedForms.OfType<SettingsWing>().Single(w => w.Visible);
        window.Activate();
        bool passed = true;
        foreach (int hit in new[] { 11, 15, 17 })
        {
            Size delta = new(hit == 15 ? 0 : dx, hit == 11 ? 0 : dy);
            passed &= CheckWing(window, wing, small, delta, hit, image, "首页");
        }
        ConnectedResizeCheck.ShowPreview(window);
        SendMessage(window.Handle, 0x0112, 0x1200, 0);
        Program.Settle(350);
        window.Activate();
        passed &= CheckWing(window, wing, small, new(dx, dy), 17, image, "模拟连接");
        var lower = small;
        lower.Y += dy;
        window.Bounds = lower;
        Settle();
        passed &= CheckWing(window, wing, lower, new(0, dy), 12, image, "上边");
        small.X = work.Right - small.Width - (wing.Right - window.Right) - dx / 2;
        window.Bounds = small;
        Settle();
        passed &= CheckWing(window, wing, small, new(dx, 0), 11, image, "内外切换");
        return passed ? 0 : 1;
    }

    private static bool CheckWing(Form window, SettingsWing wing, Rectangle small, Size delta, int hit, string? image, string scenario)
    {
        const int steps = 4;
        int right = Screen.FromControl(window).WorkingArea.Right;
        int extraWidth = wing.Right - small.Right;
        bool top = hit == 12;
        var large = Target(steps);
        Rectangle area = Rectangle.FromLTRB(small.Right - 32, large.Top - window.LogicalToDeviceUnits(44),
            Math.Min(right, wing.Right + delta.Width + 8), large.Bottom + 8);
        using Bitmap bitmap = new(area.Width, area.Height, PixelFormat.Format32bppRgb);
        int[][] references = new int[steps + 1][];
        for (int i = steps; i >= 0; i--)
        {
            window.Bounds = Target(i);
            Settle();
            CheckPlacement(Target(i));
            references[i] = new int[area.Width * area.Height];
            Capture(bitmap, area.Location, references[i]);
        }
        int offset = window.LogicalToDeviceUnits(10);
        Point grip = new(hit is 12 or 15 ? small.Width / 2 : small.Width - offset,
            top ? offset : hit == 11 ? small.Height / 2 : small.Height - offset);
        nint down = Pack(window.PointToScreen(grip));
        if (SendMessage(window.Handle, 0x0084, 0, down) != hit)
            throw new InvalidOperationException("外展测试未命中主窗口抓手。");
        using CancellationTokenSource stop = new();
        using ManualResetEventSlim ready = new();
        Task<bool> reader = Task.Run(() =>
        {
            try { return Observe(); }
            finally { ready.Set(); }
        });
        ready.Wait();
        bool passed;
        try
        {
            SendMessage(window.Handle, 0x00a1, hit, down);
            for (int repeat = 0; repeat < 5; repeat++)
            {
                foreach (int level in new[] { 1, 2, 3, 4, 0, 4, 3, 2, 1, 0 })
                {
                    Rectangle next = Target(level);
                    Point screen = new(next.Left + grip.X + next.Width - small.Width,
                        next.Top + grip.Y + (top ? 0 : next.Height - small.Height));
                    SendMessage(window.Handle, 0x0200, 1, Pack(window.PointToClient(screen)));
                    if (!window.Capture) throw new InvalidOperationException($"拖边时验收窗口失去鼠标捕获，{scenario} {repeat}/{level}。");
                    CheckPlacement(next);
                    Application.DoEvents();
                }
                if (repeat == 2)
                {
                    Program.Settle(160);
                    if (window.Opacity != 1 || wing.Opacity != 1 || !window.Capture)
                        throw new InvalidOperationException("拖动暂停时没有恢复两扇窗口或已经丢失鼠标捕获。");
                }
            }
        }
        finally
        {
            if (window.Capture) SendMessage(window.Handle, 0x0202, 0, Pack(grip));
            Settle();
            stop.Cancel();
            passed = reader.GetAwaiter().GetResult();
        }
        return passed && window.Opacity == 1 && wing.Opacity == 1 && wing.Visible;

        Rectangle Target(int level)
        {
            int dx = delta.Width * level / steps, dy = delta.Height * level / steps;
            return new(small.X, small.Y - (top ? dy : 0), small.Width + dx, small.Height + dy);
        }

        void CheckPlacement(Rectangle target)
        {
            bool outside = target.Right + extraWidth <= right;
            if (window.Bounds != target || wing.Visible != outside ||
                outside && (wing.Top != target.Top || wing.Height != target.Height || wing.Right != target.Right + extraWidth))
                throw new InvalidOperationException($"预期主窗 {target}，外展 {outside}，实际 {window.Bounds}，外展 {wing.Visible}，侧窗 {wing.Bounds}。");
        }

        // 从桌面选最接近的静止帧，允许系统略过中间尺寸。整幅画面必须同时匹配同一帧。
        bool Observe()
        {
            int[] pixels = new int[area.Width * area.Height];
            HashSet<int> positions = [];
            int count = 0, misses = 0, worst = 0;
            do
            {
                Marshal.ThrowExceptionForHR(DwmFlush());
                Capture(bitmap, area.Location, pixels);
                ready.Set();
                int best = int.MaxValue, level = 0;
                for (int i = 0; i <= steps; i++)
                {
                    int differences = 0;
                    int[] reference = references[i];
                    for (int y = 0; y < area.Height && differences < best; y += 3)
                    for (int x = 0; x < area.Width; x += 3)
                    {
                        int index = y * area.Width + x;
                        int actual = pixels[index], expected = reference[index];
                        if (Math.Abs((actual >> 16 & 255) - (expected >> 16 & 255)) >= 32 ||
                            Math.Abs((actual >> 8 & 255) - (expected >> 8 & 255)) >= 32 ||
                            Math.Abs((actual & 255) - (expected & 255)) >= 32)
                            differences++;
                    }
                    if (differences < best) { best = differences; level = i; }
                }
                count++;
                positions.Add(level);
                if (best < 16) continue;
                misses++;
                if (best <= worst) continue;
                worst = best;
                if (image != null)
                {
                    bitmap.Save(Path.ChangeExtension(image, $"{scenario}.{hit}.png"), ImageFormat.Png);
                    using Bitmap referenceImage = new(area.Width, area.Height, PixelFormat.Format32bppRgb);
                    var data = referenceImage.LockBits(new Rectangle(Point.Empty, referenceImage.Size), ImageLockMode.WriteOnly, referenceImage.PixelFormat);
                    Marshal.Copy(references[level], 0, data.Scan0, pixels.Length);
                    referenceImage.UnlockBits(data);
                    referenceImage.Save(Path.ChangeExtension(image, $"{scenario}.{hit}.ref.png"), ImageFormat.Png);
                }
            } while (!stop.IsCancellationRequested);
            Console.WriteLine($"{scenario} 拖边 {hit}，{count} 帧，{positions.Count} 档，异常 {misses} 帧，最大偏差 {worst} 点。");
            return positions.Count >= 3 && misses == 0;
        }
    }
}
