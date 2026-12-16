/*
 * 文件职责：在已核验的子会话内显示一个专用的键鼠验收窗口。
 * 画面中间的色块定时变色，周围分别记录 F8、滚轮、右键和左键次数。快捷键主键漏入时切换为警示色。
 * 只处理本窗口的消息，失焦后撤掉色块。即使宿主意外退出，测试窗也会自行关闭。
 */
using System.Diagnostics;

namespace SideStage.App.FrameCheck;

internal sealed class WatchInputTarget : Form
{
    private int _keys, _wheel, _right, _clicks;
    private bool _pulse;
    private bool _shortcutReceived;
    internal static readonly Color First = Color.FromArgb(37, 153, 195);
    internal static readonly Color Second = Color.FromArgb(212, 133, 39);
    internal static readonly Color UnexpectedKey = Color.FromArgb(242, 43, 217);

    /// <summary>只在启动器指定的会话内运行，自行限制测试窗口的存活时间。</summary>
    internal static int Run(int expected)
    {
        using var process = Process.GetCurrentProcess();
        if (expected <= 0 || process.SessionId != expected) return 2;
        using var target = new WatchInputTarget();
        using var timer = new System.Windows.Forms.Timer { Interval = 280 };
        long deadline = Environment.TickCount64 + 120000;
        timer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 >= deadline) { target.Close(); return; }
            target._pulse = !target._pulse;
            target.Invalidate();
        };
        timer.Start();
        Application.Run(target);
        return 0;
    }

    /// <summary>仅统计本轮验收会发送的按键和鼠标动作，其他输入不记录。</summary>
    private WatchInputTarget()
    {
        Text = "SideStage 观看模式验收";
        BackColor = Color.FromArgb(39, 51, 58);
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen!.WorkingArea;
        TopMost = true;
        Shown += (_, _) =>
        {
            Program.SetForegroundWindow(Handle);
            Activate();
        };
        Deactivate += (_, _) => Invalidate();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F8) _keys++;
            if (e.KeyCode is Keys.S or Keys.G or Keys.W) _shortcutReceived = true;
            Invalidate();
        };
        MouseWheel += (_, _) => { _wheel++; Invalidate(); };
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _clicks++;
            if (e.Button == MouseButtons.Right) _right++;
            Invalidate();
        };
    }

    /// <summary>区分未收到、收到一次、收到两次和额外输入，给 RDP 色彩压缩预留足够的差值。</summary>
    internal static Color CountColor(int count) => count switch
    {
        0 => Color.FromArgb(179, 62, 87),
        1 => Color.FromArgb(70, 182, 106),
        2 => Color.FromArgb(107, 82, 209),
        _ => Color.White
    };

    /// <summary>失去焦点时停止显示测试信号，宿主随即停止投递输入。</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!ContainsFocus)
        {
            e.Graphics.Clear(Color.DarkSlateBlue);
            return;
        }
        Color pulse = _shortcutReceived ? UnexpectedKey : _pulse ? First : Second;
        Color[] colors = [CountColor(_keys), CountColor(_wheel), pulse, CountColor(_right), CountColor(_clicks)];
        for (int i = 0; i < colors.Length; i++)
        {
            using var brush = new SolidBrush(colors[i]);
            e.Graphics.FillRectangle(brush, ClientSize.Width * (5 + 2 * i) / 20, ClientSize.Height / 6,
                ClientSize.Width / 10, ClientSize.Height / 5);
        }
    }
}
