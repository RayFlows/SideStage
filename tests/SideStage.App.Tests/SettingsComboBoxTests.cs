/*
 * 文件名称：SettingsComboBoxTests.cs
 * 文件职责：验证收起时滚动页面、展开后浏览列表、确认和取消时的设置值。
 * 测试范围：只向测试控件的窗口句柄发送消息，键鼠和用户的预览配置保持原样。
 */
using System.Runtime.InteropServices;

namespace SideStage.App.Tests;

/// <summary>通过原生滚轮消息检查选项变化次数和页面实际滚动距离。</summary>
[TestClass]
public sealed class SettingsComboBoxTests
{
    /// <summary>模拟侧栏的多层布局，比较滚轮落在下拉框和空白处时的页面位移。</summary>
    [STATestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void ClosedSelectorScrollsPageWithoutChangingSelection(bool paper, bool scrollable)
    {
        using var viewport = new Panel
        {
            Size = new Size(320, 240),
            AutoScroll = true,
            AutoScrollMinSize = new Size(0, scrollable ? 960 : 0),
        };
        SettingsComboBox selector = paper
            ? new PaperComboBox("远端分辨率")
            : new SettingsComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        selector.Items.AddRange(["720p", "1080p", "1440p"]);
        selector.SelectedIndex = 1;
        if (paper)
        {
            var group = new SettingsList();
            group.AddRow(selector);
            viewport.Controls.Add(group);
        }
        else viewport.Controls.Add(selector);
        viewport.CreateControl();

        int changes = 0;
        selector.SelectedIndexChanged += (_, _) => changes++;
        int delta = SystemInformation.MouseWheelScrollDelta;
        Wheel(viewport, -delta);
        int afterOneStep = viewport.AutoScrollPosition.Y;
        Assert.AreEqual(scrollable, afterOneStep < 0);
        viewport.AutoScrollPosition = Point.Empty;

        // 在页首向上、页尾向下时也要检查事件次数，避免先改选项再还原导致重复应用配置。
        Wheel(selector, delta);
        Assert.AreEqual(0, viewport.AutoScrollPosition.Y);
        Wheel(selector, -delta);
        Assert.AreEqual(afterOneStep, viewport.AutoScrollPosition.Y);
        Wheel(selector, delta);
        Assert.AreEqual(0, viewport.AutoScrollPosition.Y);
        viewport.AutoScrollPosition = new Point(0, viewport.DisplayRectangle.Height);
        int bottom = viewport.AutoScrollPosition.Y;
        Wheel(selector, -delta);
        Assert.AreEqual(bottom, viewport.AutoScrollPosition.Y);
        Assert.AreEqual(0, changes);
        Assert.AreEqual(1, selector.SelectedIndex);
        Assert.IsFalse(selector.DroppedDown);
    }

    /// <summary>展开列表时保留原生滚轮和键盘操作，确认选项后焦点留在原处，滚轮重新交给设置页。</summary>
    [STATestMethod]
    public void WheelReturnsToPageAfterConfirmingSelection()
    {
        using var host = new Form { ShowInTaskbar = false, AutoScroll = true, AutoScrollMinSize = new Size(0, 960) };
        var selector = new PaperComboBox("画面缩放");
        selector.Items.AddRange(["自适应", "1:1 原像素"]);
        selector.SelectedIndex = 0;
        int changes = 0;
        selector.ConfirmedItemChanged += (_, _) => changes++;
        host.Controls.Add(selector);
        host.Show();
        Assert.IsTrue(selector.Focus());
        selector.DroppedDown = true;
        int delta = SystemInformation.MouseWheelScrollDelta;
        Wheel(selector, -delta);
        Assert.IsTrue(selector.DroppedDown);
        Assert.AreEqual(0, host.AutoScrollPosition.Y);

        SendMessageW(selector.Handle, 0x0100, (int)Keys.End, 0);
        Assert.AreEqual(0, changes);
        Assert.AreSame(selector.Items[0], selector.ConfirmedItem);
        SendMessageW(selector.Handle, 0x0100, (int)Keys.Enter, 0);
        Assert.AreEqual(1, changes);
        Assert.AreSame(selector.Items[1], selector.ConfirmedItem);
        Assert.IsFalse(selector.DroppedDown);
        Assert.IsTrue(selector.Focused);
        Assert.AreEqual(1, selector.SelectedIndex);
        Wheel(selector, -delta);
        Assert.IsTrue(host.AutoScrollPosition.Y < 0);
        Wheel(selector, delta);
        Assert.AreEqual(0, host.AutoScrollPosition.Y);
        Assert.AreEqual(1, selector.SelectedIndex);
    }

    /// <summary>方向键只移动高亮，按 Esc 或直接收起后，字段和下次展开时的选项都回到原值。</summary>
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CancelRestoresSelectionWithoutApplyingPreview(bool escape)
    {
        using var host = new Form { ShowInTaskbar = false };
        var selector = new SettingsComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        selector.Items.AddRange(["1080p", "1440p"]);
        selector.SelectedIndex = 0;
        host.Controls.Add(selector);
        host.Show();
        int changes = 0;
        selector.ConfirmedItemChanged += (_, _) => changes++;
        selector.DroppedDown = true;
        SendMessageW(selector.Handle, 0x0100, (int)Keys.Down, 0);
        Assert.AreEqual(1, selector.SelectedIndex);
        Assert.AreSame(selector.Items[0], selector.ConfirmedItem);
        if (escape) SendMessageW(selector.Handle, 0x0100, (int)Keys.Escape, 0);
        else selector.DroppedDown = false;
        Assert.IsFalse(selector.DroppedDown);
        Assert.AreEqual(0, selector.SelectedIndex);
        Assert.AreSame(selector.Items[0], selector.ConfirmedItem);
        Assert.AreEqual(0, changes);
    }

    /// <summary>按 WM_MOUSEWHEEL 的格式传递滚动增量和控件中心的屏幕坐标。</summary>
    private static void Wheel(Control target, int delta)
    {
        Point point = target.PointToScreen(new Point(target.Width / 2, target.Height / 2));
        SendMessageW(target.Handle, 0x020A, delta << 16, (ushort)point.X | ((nint)(ushort)point.Y << 16));
    }

    /// <summary>同步投递给本线程创建的测试控件，在消息返回后读取滚动位置。</summary>
    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint wParam, nint lParam);
}
