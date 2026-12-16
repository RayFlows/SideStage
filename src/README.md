# SideStage 的源码

如果您平时用的是我们发的安装包，打开之后看到的那个窗口就是 [SideStage.App](./SideStage.App/README.md)。您也可以把子会话接进自己的应用里，具体要引用哪个项目取决于您想做什么。

## 这几个项目分别是干什么的？

1. **想知道这台电脑有没有开启子会话，或者现在有没有人连着。** [SideStage.Core](./SideStage.Core/README.md) 可以直接问 Windows。比如首页「子会话功能」和「当前子会话」这两行，读的就是这里的结果。
2. **想在自己的窗口里显示子会话，或者在里面打开一个应用。** 看 [SideStage.Windows](./SideStage.Windows/README.md)。SideStage 自己也是用它来连接的。
3. **想改 SideStage 本身。** 首页、高级设置、登录凭据、启动项、检查更新这些都在 [SideStage.App](./SideStage.App/README.md)。找某一个开关可以直接看[功能目录](./SideStage.App/Features/README.md)。
4. **想知道一个程序是怎么在子会话里启动的。** [SideStage.SessionAgent](./SideStage.SessionAgent/README.md) 会在指定的子会话里运行，打开程序后把进程号和会话编号发回来。
5. **点了「安装并重启」，SideStage 自己都关了，谁来装？** 这一步由 [SideStage.Updater](./SideStage.Updater/Program.cs) 完成。从检查更新到重新打开应用的过程写在[这里](./SideStage.App/Features/Updates/README.md)。

还有一个 [Shared](./Shared/) 文件夹。比如您在主桌面和子会话里按的快捷键是同一组，两个进程都要认识这组按键，所以它们会各自编译一份 [SettingsHotkey.cs](./Shared/SettingsHotkey.cs)。

## 我只想先跑一下看看

[源码运行](../README.md#源码运行)里有启动应用的命令。如果只想看看 Windows 返回了什么，可以跑一下 [SessionProbe](../tools/README.md)，这个工具只读本机的会话信息。

[怎么交 PR](../CONTRIBUTING.md) · [怎么加功能](../docs/architecture.md) · [怎么测试](../tests/README.md) · [怎么打安装包](../packaging/windows/README.md)
