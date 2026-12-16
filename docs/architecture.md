# 我想给 SideStage 加个功能，具体写在哪里？

我们最开始做 SideStage 的时候就有一个考虑，假如后面自己写一个调度器，想把子会话直接开在调度器的窗口里，那还需要把 SideStage 的首页、高级设置、检查更新这些都搬过去吗？

所以我们把子会话单独做成了库。您可以只用 [SideStage.Core](../src/SideStage.Core/README.md) 查一下本机的会话情况，也可以用 [SideStage.Windows](../src/SideStage.Windows/README.md) 把 RDP 画面放到自己的窗口里。我们平时用的 [SideStage.App](../src/SideStage.App/README.md) 就是其中一个例子。

几个项目之间的引用关系大概是这样（箭头指向被引用的项目）：

```text
SideStage.App ──────────> SideStage.Windows ──> SideStage.Core
      └──────────────────────────────────────> SideStage.Core
SideStage.SessionAgent ──────────────────────> SideStage.Core
SideStage.Updater
```

（\*平时编译 `SideStage.Windows` 的时候还会一起编译 `SideStage.SessionAgent`，打安装包的时候会把它单独打出来。[更新器](../src/SideStage.App/Features/Updates/README.md)自己是一个独立的程序。）

## 举个例子，我想给「打开高级设置」加一个快捷键

这个功能我们已经做过了，您可以顺着下面的链接看一下。

1. **先看一下「全局快捷键设置」里面的这几行。** [ParchmentPreviewForm.cs](../src/SideStage.App/UI/MainWindow/ParchmentPreviewForm.cs) 里的 `BuildSettingsDrawer` 决定这个入口放在哪里。点进去以后有哪几项、每一项按了之后做什么，见 [ParchmentPreviewForm.Hotkey.cs](../src/SideStage.App/UI/MainWindow/ParchmentPreviewForm.Hotkey.cs) 里的 `InitializeShortcuts`。`AddSettingsHotkey` 把它们排成一行一行的，`HandleSettingsKey` 负责录入新的组合键。（[为什么这两个文件都叫 ParchmentPreviewForm？](../src/SideStage.App/UI/README.md)）
2. **试一下这组按键能不能用。** [SettingsHotkey.cs](../src/Shared/SettingsHotkey.cs) 里的 `TryBind` 会尝试向 Windows 注册这组按键。如果已经被别的应用占用了，界面会提示您换一组，原来的快捷键还可以继续用。
3. **下次打开还用这组按键。** 注册成功后，调用 [PreviewPreferences.cs](../src/SideStage.App/Settings/PreviewPreferences.cs) 里的 `SaveOpenSettingsKey`，把您选的组合记下来。
4. **在主桌面上能用，怎么点进子会话之后再按，侧栏就打不开了？** 当时我们自己用的时候也遇到了这个问题。所以连接成功后，[ParchmentPreviewForm.PreviewInput.cs](../src/SideStage.App/UI/MainWindow/ParchmentPreviewForm.PreviewInput.cs) 会把子会话编号和您选的按键交给 [ChildShortcutBinding.cs](../src/SideStage.App/Features/Hotkeys/ChildShortcutBinding.cs)，再通过 [ChildSessionShortcut.cs](../src/SideStage.Windows/Input/ChildSessionShortcut.cs) 让[子会话里的代理](../src/SideStage.SessionAgent/ChildShortcutWindow.cs)也监听这组按键。
5. **连着子会话的时候又改了一次快捷键呢？** 原来那组会取消，新的一组会重新注册。这里还有个小问题，假如您改完之后，之前按的那一下才传回来，侧栏会不会又弹出来？我们在 [PreviewInputLifecycleTests.cs](../tests/SideStage.App.Tests/PreviewInputLifecycleTests.cs) 里专门测了这个情况。

如果您只是想把默认的 `Ctrl + Alt + S` 换成别的组合，改 [SettingsHotkey.cs](../src/Shared/SettingsHotkey.cs) 里的 `Default` 就可以了。已经自己设置过快捷键的用户，下次打开还是用之前保存的那一组。

## 那我想单独加一个模块呢？

比如有人在 issue 里反馈连不上，我们想加一个「导出本次连接的诊断报告」，方便他把 Windows 版本、子会话状态和 RDP 返回的错误码一起发出来。（\*这里举个例子，目前没有这个按钮。）

如果只是想让用户复制一条错误信息，现有的[活动日志](../src/SideStage.App/Features/Logging/ActivityLogView.cs)就可以复制。如果还要整理这次连接的记录、筛选哪些信息可以发出来、选择文件保存位置，可以这样放：

```text
src/SideStage.App/
├── Features/
│   └── Diagnostics/                         新建这个文件夹
│       ├── DiagnosticReport.cs              整理本次连接的信息
│       └── DiagnosticExport.cs              保存文件、取消导出
├── Settings/
│   └── DiagnosticPreferences.cs             需要记住选项时再加
└── UI/MainWindow/
    └── ParchmentPreviewForm.cs              在已有的高级设置里加入口

tests/SideStage.App.Tests/
└── DiagnosticReportTests.cs                 检查导出的内容
```

1. **报告里要写什么？** 把需要的会话状态、错误码等传给 `DiagnosticReport` 就够了。比如要判断子会话有没有被锁定，可以直接读 [SessionSnapshot](../src/SideStage.Core/Sessions/SessionSnapshot.cs) 里的 `IsLocked`。密码、登录凭据和用户实际输入的内容都留在报告之外。
2. **用户点了导出之后做什么？** 主窗口让用户选一下保存位置，再交给 `DiagnosticExport` 写文件。如果想记住上一次选的目录，再在 [Settings](../src/SideStage.App/Settings/README.md) 里加一项。
3. **改完怎么测？** 用两次不同的连接记录，看看导出来的是哪一次的内容。再试一下点取消、目录没有写入权限这些情况。要看按钮的位置和点击之后的效果，可以在 [FrameCheck](../tests/SideStage.App.FrameCheck/README.md) 里加一个窗口测试。

## Q&A

**Q：假如我需要的信息，子会话库现在还读不到呢？**\
**A：** 比如想多查一项 Windows 会话状态，可以在 [Core/Sessions](../src/SideStage.Core/Sessions/) 里补上返回的内容，在 [Core/Platform/Windows](../src/SideStage.Core/Platform/Windows/) 里调用 Windows 去查。跟 RDP 控件有关的信息可以放在 [Windows/RemoteDesktop](../src/SideStage.Windows/RemoteDesktop/)。这样其他引用这个库的应用也可以自己决定怎么显示这项信息。

**Q：什么情况下需要新建一个项目？**\
**A：** 比如更新的时候得先把 SideStage 关掉，后面安装和重启这两步还得有个程序接着做，所以我们单独做了 `SideStage.Updater`。如果您也需要单独运行一个程序，记得一起看一下[解决方案](../SideStage.slnx)、[打包脚本](../packaging/windows/README.md)和[对应的测试](../tests/README.md)。

[返回源码目录](../src/README.md) · [怎么交 PR](../CONTRIBUTING.md)
