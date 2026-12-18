/*
 * 文件职责：从实际编译结果检查子会话库的依赖方向与桌面资源入口。
 * 验证边界：不加载 ActiveX、不执行资源中的程序或脚本，不依赖源码目录与当前工作路径。
 */
using System.Reflection;
using SideStage.Core.Sessions;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App.Tests;

/// <summary>保护其他宿主单独引用库的能力，以及桌面应用在目录迁移后的资源兼容性。</summary>
[TestClass]
public sealed class ArchitectureTests
{
    /// <summary>核心层不能引用图形框架或其他产品程序集，Windows 层不能回引桌面程序和更新器。</summary>
    [TestMethod]
    public void LibrariesDoNotDependOnTheDesktopHost()
    {
        foreach (var reference in typeof(SessionId).Assembly.GetReferencedAssemblies())
        {
            string name = reference.Name!;
            Assert.IsFalse(name.StartsWith("SideStage", StringComparison.Ordinal) || name.StartsWith("Sidetto", StringComparison.Ordinal) ||
                name.StartsWith("System.Windows.Forms", StringComparison.Ordinal) ||
                name is "PresentationCore" or "PresentationFramework" or "WindowsBase", name);
        }
        var app = typeof(ParchmentPreviewForm).Assembly.GetName().Name;
        foreach (var reference in typeof(ChildSessionPreviewControl).Assembly.GetReferencedAssemblies())
            Assert.IsFalse(reference.Name == app || reference.Name is "Sidetto.Updater" or "SideStage.Updater" or "SideStage.App", reference.Name);
    }

    /// <summary>只接收同一安装目录内的主程序，兼容旧版安装路径与名称。</summary>
    [TestMethod]
    [DataRow(@"D:\Tools\SideStage\SideStage.exe", true)]
    [DataRow(@"D:\Tools\SideStage\Sidetto.exe", true)]
    [DataRow(@"D:\Tools\SideStage\Sidetto.Updater.exe", false)]
    [DataRow(@"D:\Elsewhere\Sidetto.exe", false)]
    [DataRow(@"D:\Elsewhere\SideStage.exe", false)]
    public void UpdateRequiresRegisteredMainExecutable(string app, bool expected)
    {
        Assert.AreEqual(expected, DesktopRestart.IsInstalledApp(@"D:\Tools\SideStage\", app));
    }

    /// <summary>老版本更新后仍会打开 SideStage.exe，用户在界面和文件属性里看到 Sidetto。</summary>
    [TestMethod]
    public void InstalledNameRemainsCompatibleAfterRebranding()
    {
        var assembly = typeof(ParchmentPreviewForm).Assembly;
        Assert.AreEqual("SideStage.exe", StartupElevation.ExecutableName);
        Assert.AreEqual(StartupElevation.ExecutableName, assembly.GetName().Name + ".exe");
        Assert.AreEqual("Sidetto", Program.DisplayName);
        Assert.AreEqual(Program.DisplayName, assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product);
        Assert.AreEqual(Program.DisplayName, assembly.GetCustomAttribute<AssemblyTitleAttribute>()?.Title);
    }

    /// <summary>宿主和启动代理按固定逻辑名加载资源，物理文件迁移不能改变这个契约。</summary>
    [TestMethod]
    [DataRow("SideStage.StartupGate.exe")]
    [DataRow("SideStage.StartupInventory.ps1")]
    [DataRow("SideStage.App.GiltInnerFrame.svg")]
    [DataRow("SideStage.App.SettingsGear.png")]
    [DataRow("SideStage.App.Paperclip.svg")]
    [DataRow("SideStage.App.SideStage.ico")]
    public void DesktopResourceIsPresent(string name)
    {
        using var resource = typeof(ParchmentPreviewForm).Assembly.GetManifestResourceStream(name);
        Assert.IsNotNull(resource, name);
        Assert.IsGreaterThan(0L, resource.Length);
    }
}
