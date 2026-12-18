/*
 * 文件名称：SurfaceResizeCheck.cs
 * 文件职责：把拖边时的整窗与同一可见尺寸的静止画面逐帧对照，覆盖标题、按钮、
 *   中央表格和四角。单独采样底边无法识别这些区域的瞬时错位或擦除。
 * 测量边界：只操纵测试程序自己的未连接窗口；背板与参考帧来自同一桌面和同一构建。
 */
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SideStage.App.FrameCheck;

internal static partial class SurfaceResizeCheck
{
    private const int Stride = 12, Levels = 9, Margin = 112;

    /// <summary>在真实宿主上回放同一轴的两个方向。横向还检查打开抽屉后，右缘和被它遮挡的正文。</summary>
    internal static int Run(Form window, bool horizontal = false)
    {
        Point original = Cursor.Position;
        // 脚本用窗口消息回放拖动，物理指针若留在侧栏上，悬停底色会随行的位置变化。
        Point parked = new(window.Left - Margin, window.Top + window.Height / 2);
        GetWindowThreadProcessId(WindowFromPoint(parked), out int pid);
        if (pid != Environment.ProcessId)
            throw new InvalidOperationException("拖动测试的黑色背板被其他窗口遮挡。");
        try
        {
            Cursor.Position = parked;
            if (Cursor.Position != parked) throw new InvalidOperationException("物理指针仍被其他应用限制。");
            bool passed = Check(window, horizontal, false);
            passed &= Check(window, horizontal, true);
            if (horizontal)
            {
                passed &= RunDrawer(window, drag: true);
                passed &= RunDrawer(window, drag: false);
            }
            return passed ? 0 : 1;
        }
        finally { if (Cursor.Position == parked) Cursor.Position = original; }
    }

    /// <summary>侧栏展开时默认从真实铜边拖动。保留直接设置 Bounds 的独立入口，方便与旧测试对照。</summary>
    internal static bool RunDrawer(Form window, bool drag)
    {
        SendMessage(window.Handle, 0x0112, 0x1200, 0);
        try
        {
            // 静止参考帧需要包含开合结束时的齿轮转角，不能按显示器的刷新次数估计动画时长。
            Program.Settle(300);
            Console.WriteLine(drag ? "侧栏展开：拖动右侧铜边。" : "侧栏展开：直接设置窗口宽度。");
            return Check(window, true, false, drag);
        }
        finally { SendMessage(window.Handle, 0x0112, 0x1200, 0); }
    }

    /// <summary>先等待每个目标尺寸的绘制完成并保存参考画面，再让独立采样线程观察连续拖动。</summary>
    private static bool Check(Form window, bool horizontal, bool leading, bool dragDrawer = false)
    {
        Rectangle start = window.Bounds;
        Rectangle capture = Rectangle.Inflate(start, horizontal ? Margin : 0, horizontal ? 0 : Margin);
        if (!Screen.FromControl(window).Bounds.Contains(capture))
            throw new InvalidOperationException("被测边两侧各需要 112 像素的可见背板。");
        int[][] references = new int[Levels][];
        using Bitmap bitmap = new(capture.Width, capture.Height, PixelFormat.Format32bppRgb);
        for (int i = 0; i < Levels; i++)
        {
            window.Bounds = Target(i);
            // 比对目标是这一档的完整静止画面，不能把上一次移动后尚未刷新的子窗口当作参考。
            window.Refresh();
            Settle();
            references[i] = new int[bitmap.Width * bitmap.Height];
            Capture(bitmap, capture.Location, references[i]);
        }
        // 从左边或上边测试时先把窗口放到最宽或最高，验证第一次操作就是收窄的情况。
        window.Bounds = Target(leading ? Levels - 1 : 0);
        window.Refresh();
        Settle();
        using CancellationTokenSource stop = new();
        using ManualResetEventSlim ready = new();
        Task<bool> reader = Task.Run(() =>
        {
            try { return Sample(bitmap, capture.Location, start.Size, references, horizontal, leading, ready, stop.Token); }
            finally { ready.Set(); }
        });
        ready.Wait();
        Point grip = new(start.Width - window.LogicalToDeviceUnits(4), start.Height / 2);
        bool passed;
        try
        {
            if (dragDrawer)
            {
                // 有侧栏时鼠标由 PreviewBorderDrag 接管，不再经过系统默认的尺寸循环。
                nint down = Pack(window.PointToScreen(grip));
                const int hitRight = 11;
                if (SendMessage(window.Handle, 0x0084, 0, down) != hitRight)
                    throw new InvalidOperationException("未命中侧栏右边框。");
                SendMessage(window.Handle, 0x00a1, hitRight, down);
            }
            else SendMessage(window.Handle, 0x0231, 0, 0);
            for (int i = 1; i <= 96; i++)
            {
                int phase = i % (2 * (Levels - 1));
                int level = Math.Min(phase, 2 * (Levels - 1) - phase);
                Rectangle target = Target(leading ? Levels - 1 - level : level);
                if (dragDrawer)
                {
                    SendMessage(window.Handle, 0x0200, 1, Pack(grip + (target.Size - start.Size)));
                    if (!window.Capture || window.Bounds != target)
                        throw new InvalidOperationException($"右边框未跟随拖动：预期 {target}，实际 {window.Bounds}。");
                }
                else window.Bounds = target;
                Application.DoEvents();
            }
        }
        finally
        {
            if (dragDrawer)
            {
                if (window.Capture) SendMessage(window.Handle, 0x0202, 0, Pack(grip));
            }
            else SendMessage(window.Handle, 0x0232, 0, 0);
            stop.Cancel();
            // 失败路径也须等采样线程归还位图，再恢复尺寸及释放资源。
            try { passed = reader.GetAwaiter().GetResult(); }
            finally { window.Bounds = start; Settle(); }
        }
        return passed;

        // 固定对侧边缘，屏幕上可用同一套坐标比较所有像素。
        Rectangle Target(int level)
        {
            int dx = horizontal ? level * Stride : 0, dy = horizontal ? 0 : level * Stride;
            return new(start.X - (leading ? dx : 0), start.Y - (leading ? dy : 0), start.Width + dx, start.Height + dy);
        }
    }

    /// <summary>按窗口消息约定将有符号桌面或客户区坐标放入同一个参数。</summary>
    private static nint Pack(Point point) => (ushort)point.X | ((nint)(ushort)point.Y << 16);

    /// <summary>按屏幕显示的实际边界选择参考帧。每三像素取一点，忽略轻微纸纹变化，单独统计四个区域。</summary>
    private static bool Sample(Bitmap bitmap, Point origin, Size initial, int[][] references, bool horizontal, bool leading,
        ManualResetEventSlim ready, CancellationToken stop)
    {
        int width = bitmap.Width;
        int extent = horizontal ? bitmap.Width : bitmap.Height;
        int initialLength = horizontal ? initial.Width : initial.Height;
        int[] frame = new int[width * bitmap.Height], misses = new int[4], max = new int[4];
        int frames = 0, unaligned = 0;
        HashSet<int> positions = [];
        do
        {
            Marshal.ThrowExceptionForHR(DwmFlush());
            Capture(bitmap, origin, frame);
            ready.Set();
            int first = 0, last = extent - 1;
            while (first < last && Dark(first)) first++;
            while (last > first && Dark(last)) last--;
            int delta = leading ? Margin - first : last - (Margin + initialLength - 1);
            if (delta < 0 || delta % Stride != 0 || delta / Stride >= Levels)
            {
                if (unaligned == 0)
                {
                    Point point = new(origin.X + width / 4, origin.Y + Margin);
                    GetWindowThreadProcessId(WindowFromPoint(point), out int pid);
                    Console.WriteLine($"边界 {first}/{last}，预期初始 {Margin}/{Margin + initialLength - 1}，" +
                        $"顶部颜色 {frame[Margin * width + width / 4]:X8}，采样点所在进程 {pid}，验收进程 {Environment.ProcessId}");
                }
                unaligned++;
                continue;
            }
            positions.Add(delta);
            frames++;
            int[] reference = references[delta / Stride];
            Span<int> differences = new int[4];
            int minX = width, minY = bitmap.Height, maxX = 0, maxY = 0;
            int titleStart = width, titleEnd = 0;
            int left = horizontal ? first : 0, right = horizontal ? last : width - 1;
            int top = horizontal ? 0 : first, bottom = horizontal ? bitmap.Height - 1 : last;
            for (int y = Math.Max(0, top - 4); y < Math.Min(bitmap.Height, bottom + 5); y += 3)
            for (int x = Math.Max(0, left - 4); x < Math.Min(width, right + 5); x += 3)
            {
                int actual = frame[y * width + x], expected = reference[y * width + x];
                if (Math.Abs((actual >> 16 & 255) - (expected >> 16 & 255)) < 32 &&
                    Math.Abs((actual >> 8 & 255) - (expected >> 8 & 255)) < 32 &&
                    Math.Abs((actual & 255) - (expected & 255)) < 32) continue;
                int area = x - left < 32 || right - x < 32 ? 0 : y - top < 48 ? 1 : bottom - y < 64 ? 2 : 3;
                differences[area]++;
                if (area == 1)
                {
                    titleStart = Math.Min(titleStart, x - left);
                    titleEnd = Math.Max(titleEnd, x - left);
                }
                if (area != 3) continue;
                minX = Math.Min(minX, x - left);
                maxX = Math.Max(maxX, x - left);
                minY = Math.Min(minY, y - top);
                maxY = Math.Max(maxY, y - top);
            }
            if (differences[3] >= 16 && differences[3] > max[3])
                Console.WriteLine($"第 {frames} 帧，增量 {delta} 像素，正文偏差 {differences[3]} 点，区域 ({minX},{minY}) 至 ({maxX},{maxY})。");
            if (differences[1] >= 16 && differences[1] > max[1])
                Console.WriteLine($"第 {frames} 帧，增量 {delta} 像素，标题偏差 {differences[1]} 点，横坐标 {titleStart} 至 {titleEnd}。");
            for (int i = 0; i < differences.Length; i++)
            {
                if (differences[i] >= 16) misses[i]++;
                max[i] = Math.Max(max[i], differences[i]);
            }
        } while (!stop.IsCancellationRequested);
        string edge = horizontal ? (leading ? "左" : "右") : (leading ? "上" : "下");
        Console.WriteLine($"{edge}边 {frames} 帧，{positions.Count} 档，未匹配边界 {unaligned} 帧。" +
            $"两侧及四角/标题/底部/正文偏离帧数 {string.Join('/', misses)}，最大偏离点数 {string.Join('/', max)}");
        return positions.Count >= 4 && unaligned == 0 && misses.All(count => count == 0);

        // 黑色背板用于区分真实边界与消息队列里已经请求、尚未呈现的位置。
        bool Dark(int offset)
        {
            int index = horizontal ? bitmap.Height / 4 * width + offset : offset * width + width / 4;
            return (frame[index] >> 16 & 255) < 25;
        }
    }

    /// <summary>等待上一轮位置变更的子控件绘制和桌面合成结束，得到静止参考帧。</summary>
    private static void Settle()
    {
        for (int i = 0; i < 6; i++)
        {
            Application.DoEvents();
            Marshal.ThrowExceptionForHR(DwmFlush());
        }
    }

    /// <summary>按固定的 32 位像素格式读取测试窗及黑色背板，复用缓冲区以免采样本身造成停顿。</summary>
    private static void Capture(Bitmap bitmap, Point origin, int[] pixels)
    {
        using (Graphics g = Graphics.FromImage(bitmap)) g.CopyFromScreen(origin, Point.Empty, bitmap.Size);
        BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { bitmap.UnlockBits(data); }
    }

    /// <summary>等待桌面合成下一帧。</summary>
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    /// <summary>检查进程外窗口是否覆盖屏幕采样点。</summary>
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    /// <summary>报告被采样窗口的进程编号。</summary>
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int processId);
    /// <summary>让被测窗进入或结束系统拖边生命周期。</summary>
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
