/*
 * 文件职责：在远程画面的可见部分接住本机误触，保留侧栏、标题栏及本机滚动条的操作。
 * 绘制约定：使用原生分层子窗口，透明度取可命中的最低值，桌面仍由 ActiveX 实时绘制。
 * 输入边界：真正的键鼠阻断由预览库完成，本控件只管理本机焦点和误触提醒。
 */
using System.Runtime.InteropServices;

namespace SideStage.App;

internal sealed class WatchSurface : Control
{
    /// <summary>初始隐藏，核验桌面并开始拦截时才加入本机命中区域。</summary>
    internal WatchSurface()
    {
        Visible = false;
        // 初次布局、隐藏工作区时可见范围可能为空。创建分层窗口需要非零尺寸。
        MinimumSize = new Size(1, 1);
        TabStop = false;
        AccessibleName = "观看模式";
        BackColor = Color.Black;
        SetStyle(ControlStyles.Selectable, true);
    }

    /// <summary>首次打开和反复切换都紧邻预览的前一层。已在预览前面时，移除自身会让预览序号减一。</summary>
    internal void PlaceAbove(Control preview)
    {
        var controls = preview.Parent!.Controls;
        int target = controls.GetChildIndex(preview);
        int current = controls.GetChildIndex(this);
        if (current < target) target--;
        if (current != target) controls.SetChildIndex(this, target);
    }

    /// <summary>透明度为零时系统会让点击穿透。此处保留一个透明度单位以便在本机接收点击。</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!SetLayeredWindowAttributes(Handle, 0, 1, 2))
            throw new System.ComponentModel.Win32Exception();
    }

    /// <summary>由桌面合成器在画面上方叠放提示接收层。</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x80000;
            return parameters;
        }
    }

    /// <summary>吞掉观看期间的按键，防止方向键或回车触发窗口内的其他操作。</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        keyData is Keys.Escape or (Keys.Alt | Keys.F4) or (Keys.Alt | Keys.Space)
            ? base.ProcessCmdKey(ref msg, keyData) : true;

    /// <summary>设置整个原生子窗口的透明度。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint flags);
}
