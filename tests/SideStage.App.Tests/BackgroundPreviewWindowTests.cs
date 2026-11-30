/*
 * 文件职责：用真实的 Windows 窗口验证预览收起后的原生状态，以及任务栏发回的还原和关闭命令。
 * 隔离范围：使用普通测试窗模拟 RDP 宿主，保留并核对其子窗口句柄，不建立第二条远程连接。
 */
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SideStage.App.Tests;

/// <summary>锁定已连接窗口的关键约束：后台预览仍有原来的窗口、有效尺寸及可返回的任务栏入口。</summary>
[TestClass]
public sealed class BackgroundPreviewWindowTests
{
    /// <summary>以正常和最大化两种状态进入后台，通过系统还原命令返回并检查原有预览。</summary>
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RestorePreservesLiveWindow(bool maximized)
    {
        using var host = new Form();
        using var surface = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(surface);
        host.Show();
        if (maximized) host.WindowState = FormWindowState.Maximized;
        nint surfaceHandle = surface.Handle;
        Size viewport = surface.ClientSize;
        using var taskbar = new BackgroundPreviewWindow(host);
        taskbar.Park();
        Assert.IsFalse(IsWindowVisible(host.Handle));
        Assert.IsFalse(IsIconic(host.Handle));
        Assert.IsTrue(IsIconic(taskbar.Handle));
        Assert.AreEqual(viewport, surface.ClientSize);
        SendMessageW(taskbar.Handle, 0x0112, 0xf120, 0);
        Assert.IsTrue(taskbar.IsDisposed);
        Assert.IsTrue(IsWindowVisible(host.Handle));
        Assert.AreEqual(maximized ? FormWindowState.Maximized : FormWindowState.Normal, host.WindowState);
        Assert.AreEqual(surfaceHandle, surface.Handle);
    }

    /// <summary>用户从任务栏关闭时，宿主应先显示，再执行一次可以取消的原始关闭流程。</summary>
    [STATestMethod]
    public void TaskbarCloseHonorsPreviewConfirmation()
    {
        using var host = new Form();
        host.Show();
        int requests = 0;
        host.FormClosing += (_, e) => { requests++; e.Cancel = true; };
        using var taskbar = new BackgroundPreviewWindow(host);
        taskbar.Park();
        SendMessageW(taskbar.Handle, 0x0010, 0, 0);
        Assert.AreEqual(1, requests);
        Assert.IsTrue(IsWindowVisible(host.Handle));
        Assert.IsFalse(host.IsDisposed);
        Assert.IsTrue(taskbar.IsDisposed);
    }

    /// <summary>读取 Windows 的实际最小化标志，独立于 WinForms 的托管窗口状态。</summary>
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);

    /// <summary>读取窗口及其上级的原生可见标志，核对桌面和任务栏的切换结果。</summary>
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    /// <summary>向本测试创建的任务栏入口同步投递 Windows 窗口管理命令。</summary>
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, int msg, nint w, nint l);
}
