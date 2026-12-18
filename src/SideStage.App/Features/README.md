# 高级设置里这些功能分别写在哪儿？

如果您已经找到了对应的按钮，想知道点下去之后做了些什么，可以从下面几个地方开始看。侧栏里各项的排列顺序在 [BuildSettingsDrawer](../UI/MainWindow/ParchmentPreviewForm.cs) 里。

1. **环境检查、连接和注销。** [Connection](./Connection/) 里有首页的系统版本判断和会话状态说明。点右上角的 × 要不要弹窗，见[主窗口关窗的处理](../UI/MainWindow/ParchmentPreviewForm.Close.cs)。确认完再核对一次子会话编号的地方在 [PreviewClose.cs](./Connection/PreviewClose.cs)。
2. **登录凭据。** [InlineCredentialEditor.cs](./Credentials/InlineCredentialEditor.cs) 是侧栏里的输入页面，[CredentialConnectionGuide.cs](./Credentials/CredentialConnectionGuide.cs) 决定什么时候打开它。点「保存凭据」时，[CredentialSaveCheck.cs](./Credentials/CredentialSaveCheck.cs) 会请 [Windows 验证一次](../../SideStage.Windows/Platform/Windows/WindowsChildSessionCredentialVerifier.cs)。假如这次输错了密码，之前保存在 [Windows 凭据管理器](../../SideStage.Windows/Platform/Windows/WindowsChildSessionCredentialStore.cs)里的那一份还可以继续用。
3. **静音和最小化。** [Preview](./Preview/) 里，[AudioPreviewReconnect.cs](./Preview/AudioPreviewReconnect.cs) 负责切换声音后连回原来的子会话，[BackgroundPreviewWindow.cs](./Preview/BackgroundPreviewWindow.cs) 负责连接时把窗口放到后台。分辨率和自适应缩放可以看 [RemoteDesktop](../../SideStage.Windows/RemoteDesktop/)。
4. **游戏鼠标模式。** [GameMouse](./GameMouse/) 里，[GameMouseController.cs](./GameMouse/GameMouseController.cs) 负责开关和切换目标。比如按住 Alt 能不能把鼠标移出窗口，点回画面之后鼠标能在哪个范围内移动，可以看 [PreviewMouseCapture.cs](./GameMouse/PreviewMouseCapture.cs)。
5. **观看模式和全局快捷键。** 进入观看模式时怎么暂停游戏鼠标、点了画面要不要弹窗，可以看[这里](../UI/MainWindow/ParchmentPreviewForm.WatchMode.cs)。如果快捷键在主桌面里能用，点进子会话就用不了，可以先看 [ChildShortcutBinding.cs](./Hotkeys/ChildShortcutBinding.cs)。连续按了几次快捷键，顶部只显示最后一次的结果，见 [ShortcutBanner.cs](./Hotkeys/ShortcutBanner.cs)。
6. **子会话启动项。** 扫描、单独关掉某个应用、批量开关和卸载时的恢复都在 [Startup](./Startup/README.md)。Sidetto 自己启动时要不要请求管理员权限也在这里。
7. **远程连接与主桌面。** [Windows 远程桌面](./Recovery/) 处理的是您从另一台电脑连进这台电脑，之后又断开远程桌面的情况。Sidetto 窗口里的「断开连接」走的是主窗口的 `DisconnectPreview`。如果手机上的 UU 远程连到了子会话，怎么让它切回主桌面，可以看 [RemoteControl](./RemoteControl/README.md)。
8. **检查更新。** 启动时检查、手动检查、选下载源和安装更新的过程见 [Updates](./Updates/README.md)。
9. **活动日志。** [Logging](./Logging/) 里，RDP 返回的错误码怎么显示看 [RdpActivityLog.cs](./Logging/RdpActivityLog.cs)，日志保留多久看 [ActivityLogStore.cs](./Logging/ActivityLogStore.cs)，日志框和右边的滚动条看 [PaperTextFrame.cs](../UI/Controls/PaperTextFrame.cs)。

[返回桌面应用](../README.md) · [改界面](../UI/README.md) · [改配置](../Settings/README.md)
