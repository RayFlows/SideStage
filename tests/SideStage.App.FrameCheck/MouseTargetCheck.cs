/*
 * 文件职责：在现有子会话中检查实际接收鼠标的前台窗口，用于区分桌面输入就绪与游戏获得焦点。
 * 默认检查读取窗口、令牌提升状态和光标信息。独立的转向验收会发送一对横向位移，并比对画面。
 */
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SideStage.Core.Platform.Windows;
using SideStage.Core.Processes;
using SideStage.Windows.Processes;
using SideStage.Windows.RemoteDesktop;
using System.IO.Pipes;
using System.Security.Principal;

namespace SideStage.App.FrameCheck;

internal static class MouseTargetCheck
{
    /// <summary>在实际游戏画面已锁鼠标时，验证宿主能仅靠状态查询获得锁点，全程不发送非零位移。</summary>
    internal static async Task<int> ReadLiveLockAsync()
    {
        var target = new WindowsSessionInspector().TryGetChildSession();
        if (target?.IsDesktopReady != true) throw new InvalidOperationException("需要已连接且可输入的子会话。");
        using var relay = new ChildMouseRelay(target.Id, onlyWhenCursorHidden: true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await relay.Ready.WaitAsync(timeout.Token);
        var frame = new Rectangle(0, 0, 1920, 1080);
        while (true)
        {
            if (relay.Completion.IsCompleted) await relay.Completion;
            if (relay.RefreshCursorLock(frame) is Point point)
            {
                Console.WriteLine($"宿主在静止时读到锁点 {point}，非零位移批次 {relay.AcceptedMoves + relay.NativePointerMoves}。");
                return 0;
            }
            await Task.Delay(35, timeout.Token);
        }
    }

    /// <summary>通过正式的会话启动器投递同一诊断程序，取得属于该次采样的结果。</summary>
    internal static async Task<int> InspectAsync()
    {
        var child = new WindowsSessionInspector().TryGetChildSession();
        if (child?.IsDesktopReady != true) throw new InvalidOperationException("需要当前已连接的子会话。");
        var id = Guid.NewGuid();
        string output = ResultPath(id);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var request = new ChildProcessStartRequest(Environment.ProcessPath!, ["--observe-mouse-target", id.ToString("N")]);
            using var probe = await new WindowsChildSessionProcessLauncher().StartAsync(child.Id, request, timeout.Token);
            await probe.WaitForExitAsync(timeout.Token);
            Console.WriteLine(await File.ReadAllTextAsync(output));
            return 0;
        }
        finally { File.Delete(output); }
    }

    /// <summary>从前台窗口所属线程读取游戏实际接收输入时的光标状态和进程权限。</summary>
    internal static int Observe(Guid id)
    {
        Thread.Sleep(500); // 让一次性启动代理完成 PID 核验与接管。
        var hwnd = GetForegroundWindow();
        GetWindowThreadProcessId(hwnd, out int pid);
        using var process = Process.GetProcessById(pid);
        CursorInfo cursor = new() { Size = Marshal.SizeOf<CursorInfo>() };
        bool cursorKnown = GetCursorInfo(ref cursor);
        bool clipKnown = GetClipCursor(out var clip);
        File.WriteAllText(ResultPath(id), $"前台={process.ProcessName}；提升状态={Elevation(pid)}；" +
            $"光标可见={(cursorKnown ? (cursor.Flags & 1) != 0 : null)}；位置={cursor.Position}；" +
            $"限制已读取={clipKnown}；限制边界={clip.Left},{clip.Top},{clip.Right},{clip.Bottom}；桌面={SystemInformation.VirtualScreen}；" +
            $"诊断进程提升状态={Elevation(Environment.ProcessId)}");
        return 0;
    }

    /// <summary>仅申请系统查询权限，无法读取时保留错误码，避免把未知状态误报为普通权限。</summary>
    private static string Elevation(int pid)
    {
        using var process = OpenProcess(0x1000, false, pid);
        if (process.IsInvalid || !OpenProcessToken(process, 8, out var token))
            return $"未知（{Marshal.GetLastWin32Error()}）";
        using (token)
            return GetTokenInformation(token, 20, out int elevated, sizeof(int), out _)
                ? elevated == 0 ? "普通" : "已提升"
                : $"未知（{Marshal.GetLastWin32Error()}）";
    }

    /// <summary>按本次随机编号定位用户临时目录内的单个结果文件。</summary>
    private static string ResultPath(Guid id) => Path.Combine(Path.GetTempPath(), $"SideStage-mouse-target-{id:N}.txt");

    /// <summary>通过实际的鼠标通道发送一对相反的位移。观察端仅在原神为前台且光标隐藏时允许测量。</summary>
    internal static async Task<int> MeasureAsync(Guid? existingObserver = null)
    {
        var child = new WindowsSessionInspector().TryGetChildSession();
        if (child?.IsDesktopReady != true) throw new InvalidOperationException("需要当前已连接的游戏子会话。");
        var id = existingObserver ?? Guid.NewGuid();
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new PipeSecurity();
        acl.SetSecurityDescriptorSddlForm($"D:P(D;;GA;;;NU)(A;;GA;;;{identity.User!.Value})");
        acl.SetOwner(identity.User);
        using var pipe = NamedPipeServerStreamAcl.Create($"SideStage-Camera-{id:N}", PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, acl);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        using var observer = existingObserver.HasValue ? null : await new WindowsChildSessionProcessLauncher().StartAsync(child.Id,
            new ChildProcessStartRequest(Environment.ProcessPath!, ["--observe-camera", id.ToString("N")]), ct);
        await pipe.WaitForConnectionAsync(ct);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        if (await reader.ReadLineAsync(ct) != "ready") throw new InvalidOperationException("窗口或光标状态不适合测量。");
        using var relay = new ChildMouseRelay(child.Id);
        await relay.Ready.WaitAsync(ct);
        await writer.WriteLineAsync("begin");
        foreach (int dx in new[] { 36, -36 })
        {
            if (await reader.ReadLineAsync(ct) != "move") throw new InvalidOperationException("游戏失去焦点。");
            long count = relay.AcceptedMoves;
            relay.Move(dx, 0);
            while (relay.AcceptedMoves == count)
            {
                if (relay.Completion.IsCompleted) await relay.Completion;
                await Task.Delay(10, ct);
            }
            await writer.WriteLineAsync("sent");
        }
        string? result = await reader.ReadLineAsync(ct);
        Console.WriteLine(result);
        if (!existingObserver.HasValue) File.Delete(ResultPath(id));
        return result?.StartsWith("通过", StringComparison.Ordinal) == true ? 0 : 1;
    }

    /// <summary>普通权限观察端留在原游戏桌面，由 Windows 授权后的测试宿主调用正式鼠标通道。</summary>
    internal static async Task<int> MeasureElevatedAsync()
    {
        var child = new WindowsSessionInspector().TryGetChildSession();
        if (child?.IsDesktopReady != true) throw new InvalidOperationException("需要当前已连接的游戏子会话。");
        var id = Guid.NewGuid();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        using var observer = await new WindowsChildSessionProcessLauncher().StartAsync(child.Id,
            new ChildProcessStartRequest(Environment.ProcessPath!, ["--observe-camera", id.ToString("N")]), timeout.Token);
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            info.ArgumentList.Add("--drive-camera");
            info.ArgumentList.Add(id.ToString("N"));
            using var driver = Process.Start(info)!;
            await driver.WaitForExitAsync(timeout.Token);
            if (File.Exists(ResultPath(id))) Console.WriteLine(await File.ReadAllTextAsync(ResultPath(id)));
            return driver.ExitCode;
        }
        finally { File.Delete(ResultPath(id)); }
    }

    /// <summary>比较静止、向右移动、反向移动后的画面。像素只用于此次测量，不写入磁盘。</summary>
    internal static int ObserveCamera(Guid id)
    {
        using var pipe = new NamedPipeClientStream(".", $"SideStage-Camera-{id:N}", PipeDirection.InOut);
        pipe.Connect(40000);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        if (!GameIsFocused()) { writer.WriteLine("unavailable"); return 1; }
        writer.WriteLine("ready");
        if (reader.ReadLine() != "begin") return 1;
        var idle = SampleScene();
        Thread.Sleep(120);
        var start = SampleScene();
        var scenes = new List<byte[]> { start };
        for (int i = 0; i < 2; i++)
        {
            if (!GameIsFocused()) { writer.WriteLine("unavailable"); return 1; }
            writer.WriteLine("move");
            if (reader.ReadLine() != "sent") return 1;
            Thread.Sleep(240);
            if (!GameIsFocused()) { writer.WriteLine("unavailable"); return 1; }
            scenes.Add(SampleScene());
        }
        var baseline = Compare(idle, start);
        var forward = Compare(start, scenes[1]);
        var reverse = Compare(scenes[1], scenes[2]);
        var end = Compare(start, scenes[2]);
        bool passed = Math.Abs(baseline.Shift) <= 1 && baseline.Agreement >= .60 && Math.Abs(forward.Shift) >= 2 &&
            Math.Abs(forward.Shift + reverse.Shift) <= 2 && Math.Abs(end.Shift) <= 2 && end.Agreement >= .60 &&
            forward.Agreement >= .60 && reverse.Agreement >= .60;
        string result = $"{(passed ? "通过" : "未观察到可复核的往返转向")}。静止={baseline}，横移={forward}，反向={reverse}，复位={end}";
        File.WriteAllText(ResultPath(id), result);
        writer.WriteLine(result);
        return passed ? 0 : 1;
    }

    /// <summary>限制位移验收到实际游戏的隐藏光标状态，退出菜单或切换窗口即停止。</summary>
    private static bool GameIsFocused()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
        if (pid == 0) return false;
        using var foreground = Process.GetProcessById(pid);
        CursorInfo cursor = new() { Size = Marshal.SizeOf<CursorInfo>() };
        return (foreground.ProcessName is "YuanShen" or "GenshinImpact") &&
            GetCursorInfo(ref cursor) && (cursor.Flags & 1) == 0;
    }

    /// <summary>从前台游戏客户区的中上部均匀采样亮度，避开屏幕边缘的固定界面。</summary>
    private static byte[] SampleScene()
    {
        nint game = GetForegroundWindow();
        if (!GetClientRect(game, out var rect)) throw new InvalidOperationException("无法读取游戏客户区。");
        Point start = new(rect.Width / 5, rect.Height / 4);
        if (!ClientToScreen(game, ref start)) throw new InvalidOperationException("无法定位游戏画面。");
        using var image = new Bitmap(Math.Max(320, rect.Width * 3 / 5), Math.Max(32, rect.Height / 4));
        using (var graphics = Graphics.FromImage(image))
            graphics.CopyFromScreen(start, Point.Empty, image.Size);
        var pixels = new byte[320 * 32];
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 320; x++)
        {
            var c = image.GetPixel(x * image.Width / 320, y * image.Height / 32);
            pixels[y * 320 + x] = (byte)((c.R + 2 * c.G + c.B) / 4);
        }
        return pixels;
    }

    /// <summary>逐块匹配场景纹理，用一致移动的区域占比判断转向，避免动态角色独自贡献整幅图的误差。</summary>
    private static (int Shift, double Agreement) Compare(byte[] first, byte[] second)
    {
        List<int> votes = [];
        for (int row = 0; row < 32; row += 8)
        for (int column = 48; column + 24 <= 272; column += 24)
        {
            int best = 0;
            double highest = .80;
            for (int shift = -48; shift <= 48; shift++)
            {
                int a = 0, b = 0, aa = 0, bb = 0, ab = 0;
                for (int y = row; y < row + 8; y++)
                for (int x = column; x < column + 24; x++)
                {
                    int i = 320 * y + x;
                    int u = first[i], v = second[i + shift];
                    a += u; b += v; aa += u * u; bb += v * v; ab += u * v;
                }
                const int count = 8 * 24;
                double varA = aa - a * (double)a / count, varB = bb - b * (double)b / count;
                if (Math.Min(varA, varB) < 16 * count) continue;
                double correlation = (ab - a * (double)b / count) / Math.Sqrt(varA * varB);
                if (correlation > highest || (correlation == highest && Math.Abs(shift) < Math.Abs(best)))
                    (best, highest) = (shift, correlation);
            }
            if (highest > .80) votes.Add(best);
        }
        if (votes.Count < 8) return (0, 0);
        votes.Sort();
        int median = votes[votes.Count / 2];
        // 摄像机旋转时，透视投影使边缘纹理的水平位移比中央大；静止判据仍使用两像素的绝对容差。
        double tolerance = Math.Max(2, Math.Abs(median) * .25);
        return (median, Math.Round(votes.Count(v => Math.Abs(v - median) <= tolerance) / (double)votes.Count, 2));
    }

    /// <summary>以可重复的合成画面对照静止、小区域动画与镜头往返，避免仅凭画面发生变化判为转向。</summary>
    internal static int CheckMetric()
    {
        byte[] original = new byte[320 * 32];
        new Random(489).NextBytes(original);
        byte[] animation = (byte[])original.Clone(), moved = new byte[original.Length];
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 320; x++)
        {
            int i = 320 * y + x;
            if (x is >= 132 and <= 168) animation[i] = (byte)(255 - original[i]);
            moved[i] = original[320 * y + (x + 15) % 320];
        }
        if (Compare(original, animation).Shift != 0 || Compare(original, original).Shift != 0 ||
            Compare(original, moved) != (-15, 1d) || Compare(moved, original) != (15, 1d))
            throw new InvalidOperationException("镜头位移判定未通过对照。");
        Console.WriteLine("静止、小区域动画和往返平移均符合预期。");
        return 0;
    }

    /// <summary>读取前台游戏客户区尺寸。</summary>
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rectangle client);
    /// <summary>把客户区采样位置转换为屏幕坐标。</summary>
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { internal int Size, Flags; internal nint Cursor; internal Point Position; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenRect { internal int Left, Top, Right, Bottom; }
    /// <summary>直接读取游戏设置的限制区域，区分真实单点裁切与 API 查询失败。</summary>
    [DllImport("user32.dll")] private static extern bool GetClipCursor(out ScreenRect rect);
    /// <summary>读取实际前台窗口。</summary>
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    /// <summary>取得窗口所属进程。</summary>
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    /// <summary>读取输入桌面的光标状态。</summary>
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo cursor);
    /// <summary>取得只读进程句柄。</summary>
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    /// <summary>打开可查询的进程令牌。</summary>
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    /// <summary>读取令牌是否已提升。</summary>
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int elevated, int size, out int needed);
}
