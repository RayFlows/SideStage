# SideStage.SessionAgent

我们在主桌面上点一下某个应用，它一般就开在主桌面。那如果想让它直接开在子会话里呢？

SideStage 会先在指定的子会话里运行 `SideStage.SessionAgent.exe`，再由它打开这个应用。这样您在主桌面就可以知道，刚刚打开的程序在哪个会话里，进程号是多少。

## 具体是怎么做的？

1. 主桌面这边，[WindowsChildSessionProcessLauncher](../SideStage.Windows/Processes/WindowsChildSessionProcessLauncher.cs) 会先检查目标子会话的状态，再通过 [Windows 任务计划程序](../SideStage.Windows/Processes/WindowsTaskSchedulerChildSessionProcessStarter.cs) 启动代理。
2. 子会话这边，[Program.cs](./Program.cs) 会核对自己所在的会话编号，打开应用，把进程号和会话编号一起发回来。两边传递的信息写在 [SessionAgentProtocol.cs](../SideStage.Core/Processes/SessionAgentProtocol.cs) 里。
3. 主桌面确认接手以后，就可以通过 [WindowsManagedChildProcess](../SideStage.Windows/Processes/WindowsManagedChildProcess.cs) 查询刚刚打开的程序了。如果程序已经打开，主桌面那边一直没确认，代理会结束本次启动的程序。

除了打开应用，子会话里的[快捷键](./ChildShortcutWindow.cs)和[输入检查](./DesktopInputProbe.cs)也在这里处理。

## Q&A

**Q：我自己引用了库，发布的时候需要带上这个 exe 吗？**\
**A：** 用到了上面这些功能就需要。平时直接编译 [SideStage.Windows](../SideStage.Windows/SideStage.Windows.csproj) 会一起编译代理。我们自己[打安装包](../../packaging/windows/README.md)的时候会单独发布一份代理，放到 `SideStage.exe` 旁边。

[返回源码目录](../README.md) · [进程相关测试](../../tests/SideStage.Core.Tests/Processes/)
