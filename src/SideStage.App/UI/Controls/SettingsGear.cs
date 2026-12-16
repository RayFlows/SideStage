/*
 * 文件职责：在主窗口上沿显示可点击的黄铜齿轮或回形针。
 * 使用逐像素透明的附属窗口，主窗仍按原来的铜框裁切，RDP 的可点击区域保持完整。
 */
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SideStage.App;

internal sealed class SettingsGear : Form
{
    private readonly SettingsArtwork _artwork;
    private SettingsEntryStyle _style;
    private float _angle;
    private bool _hover;
    private bool _inResizeFrame;

    /// <summary>让装饰跟随所属窗口的层级，不单独出现在任务栏或切换列表里。</summary>
    internal SettingsGear(SettingsArtwork artwork, EventHandler toggle)
    {
        _artwork = artwork;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        AccessibleName = "高级设置";
        AccessibleRole = AccessibleRole.PushButton;
        Cursor = Cursors.Hand;
        MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) toggle(sender, e); };
        MouseEnter += (_, _) => { _hover = true; RenderFace(); };
        MouseLeave += (_, _) => { _hover = false; RenderFace(); };
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>开启逐像素合成，让透明边缘透出桌面，点击时由主窗口安排输入焦点。</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x80000 | 0x08000000 | 0x80; // LAYERED、NOACTIVATE、TOOLWINDOW
            return parameters;
        }
    }

    /// <summary>位移时复用原像素。尺寸、转角或样式变化时才更新位图。</summary>
    internal void Place(Form owner, Rectangle bounds, SettingsEntryStyle style, float angle)
    {
        bool changed = !Visible || Size != bounds.Size || _style != style || _angle != angle;
        _style = style;
        _angle = angle;
        bool ownerChanged = Owner != owner;
        if (ownerChanged)
        {
            // 从侧页回到主窗的过程中，先解除旧的所属关系，避免把祖先窗体判为循环引用。
            Owner = null;
            Owner = owner;
        }
        if (TopMost != owner.TopMost) TopMost = owner.TopMost;
        if (Bounds != bounds) Bounds = bounds;
        if (!Visible)
        {
            // 还原窗口时保留当前正在编辑的设置项。装饰窗无须参与 WinForms 的焦点导航。
            var active = owner.ContainsFocus ? owner.ActiveControl : null;
            Show();
            if (active is { IsDisposed: false, Focused: false } && owner.ActiveControl == active)
                active.Focus();
        }
        if (changed) RenderFace();
        if (ownerChanged)
            SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x13); // 保持现有位置、尺寸和焦点，排在新宿主的铜框之上。
    }

    /// <summary>更新同组窗口的前后顺序，保留用户当前正在操作的窗口。</summary>
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>拖动时由整窗合成层接管齿轮，隐藏独立表面的像素，保留窗口和焦点。</summary>
    internal void UseResizeFrame(bool active)
    {
        if (_inResizeFrame == active || IsDisposed) return;
        _inResizeFrame = active;
        if (Visible) RenderFace();
    }

    /// <summary>将当前角度的图案画到拖动帧的透明上沿，横坐标相对右边框保持固定。</summary>
    internal void PaintOnFrame(Graphics g, int left) =>
        _artwork.Paint(g, new Rectangle(left, 0, Width, Height), _style, _angle, _hover);

    /// <summary>上传含半透明边缘的图案。齿轮孔洞和夹丝间留极浅的命中面，避免点空后拖动标题栏。</summary>
    private void RenderFace()
    {
        if (IsDisposed || Disposing || Width <= 0 || Height <= 0) return;
        using Bitmap face = new(Width, Height, PixelFormat.Format32bppPArgb);
        if (!_inResizeFrame)
        {
            using Graphics g = Graphics.FromImage(face);
            using SolidBrush hit = new(Color.FromArgb(1, 0, 0, 0));
            if (_style == SettingsEntryStyle.Brass) g.FillEllipse(hit, ClientRectangle);
            else
            {
                using Pen wire = new(hit, Width * .32f);
                g.DrawLine(wire, Width * .15f, Height * .84f, Width * .76f, Height * .23f);
                g.FillEllipse(hit, Width * .52f, 0, Width * .45f, Height * .46f);
            }
            _artwork.Paint(g, ClientRectangle, _style, _angle, _hover);
        }
        BronzeCornerEdges.CornerWindow.Upload(Handle, face);
    }
}
