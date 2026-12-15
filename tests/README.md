# 改完之后怎么测？

先在仓库根目录运行下面两条命令。提交到 `main` 的 PR 也会在 Windows 上[跑一遍这两条命令](../.github/workflows/windows-pr-check.yml)。

```powershell
dotnet build SideStage.slnx -c Release
dotnet test SideStage.slnx -c Release --no-build
```

## 我的测试写在哪里？

1. **改了子会话库。** [SideStage.Core.Tests](./SideStage.Core.Tests/) 里同时有 `SideStage.Core` 和 `SideStage.Windows` 的测试。比如自适应缩放算出来的画面大小对不对，见 [PreviewViewportTests.cs](./SideStage.Core.Tests/RemoteDesktop/PreviewViewportTests.cs)。
2. **改了 SideStage 自己的功能。** 看 [SideStage.App.Tests](./SideStage.App.Tests/)。比如改过一次快捷键，之前那组按键的消息晚了一点才到，会不会又把侧栏打开？这个例子在 [PreviewInputLifecycleTests.cs](./SideStage.App.Tests/PreviewInputLifecycleTests.cs) 里。
3. **改了界面，想实际点一下看看。** [SideStage.App.FrameCheck](./SideStage.App.FrameCheck/README.md) 会把窗口打开，检查文字有没有被挡住、鼠标能不能点到、拖动之后画面有没有问题。这部分需要您单独运行。
4. **改了安装包或者更新器。** [UpdaterFixture](./UpdaterFixture/) 是专门用来测更新的小程序。具体怎么用它来测升级、取消和重启，见[打包和安装测试](../packaging/windows/README.md)。

## Q&A

**Q：怎么有几项跳过了？**\
**A：** [ProcessTransportTests.cs](./SideStage.Core.Tests/Processes/ProcessTransportTests.cs) 里有两项会在本机创建临时计划任务。您想一起测的话，在已解锁的 Windows 桌面上新开一个 PowerShell 窗口，编译完之后在仓库根目录运行：

```powershell
$env:SIDESTAGE_TEST_TRANSPORT = '1'
dotnet test SideStage.slnx -c Release --no-build
```

关掉这个 PowerShell 窗口后，下次打开就不用专门去关这个选项了。

**Q：我想测的其实是在子会话里打开应用，断开再连回来，原来那个应用还在不在。**\
**A：** [ChildSessionCheck](../tools/README.md) 里正好有这个例子。它会用到真实的子会话，建议在专门用来测试的电脑上跑。

[返回源码目录](../src/README.md) · [怎么交 PR](../CONTRIBUTING.md)
