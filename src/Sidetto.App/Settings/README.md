# Sidetto 的设置存在哪儿？

如果您把窗口拉大，改了分辨率，又把子会话静音了，关掉 Sidetto 再打开，这几个设置还会保留。它们都存在当前 Windows 账户的注册表里，位置是 `HKEY_CURRENT_USER\Software\Sidetto`。

从 SideStage 升级过来的话，第一次打开主窗口时，[UserDataMigration.cs](./UserDataMigration.cs) 会把原来存在 `HKEY_CURRENT_USER\Software\SideStage` 的设置逐项搬过来。假如两个位置都存了窗口大小，且大小不同，就用 Sidetto 里存的那一份，原来那份也会保留。

## 具体是哪一项？

1. **画面、声音和操作习惯。** [PreviewPreferences.cs](./PreviewPreferences.cs) 记录分辨率、缩放、宽高比、静音、设置按钮样式、观看模式、游戏鼠标和两项「不再提示」。比如先填了 1728 × 972，后来又切到 1080p，下次打开还是 1080p，选回「自定义」就能看到上次填的 1728 × 972。
2. **窗口大小。** [WindowSizeMemory.cs](./WindowSizeMemory.cs) 负责记住窗口大小，默认窗口和旧版窗口用的值名分别是 `WindowSize` 和 `ClassicWindowSize`。
3. **远程断开后接回主桌面。** [RecoveryPreferences.cs](./RecoveryPreferences.cs) 记录您上次选了什么。这次打开应用有没有管理员权限，由[主窗口](../UI/MainWindow/ParchmentPreviewForm.Recovery.cs)另外检查。
4. **检查更新。** [UpdatePreferences.cs](./UpdatePreferences.cs) 分别记录启动时检查更新、接收测试版、跳过的版本和下载来源。比如您选了 GitHub，这次下载时网络中断，Sidetto 自动换到 CNB 继续下载。下次打开更新窗口，依然会选中 GitHub。
5. **全局快捷键。** `OpenSettingsHotkey`、`WatchModeHotkey` 和 `GameMouseHotkey` 分别对应高级设置、观看模式和游戏鼠标。升级时优先沿用您保存的组合。比如旧版已经用 `Ctrl + Alt + W` 打开高级设置，升级后仍然可以用它打开设置，观看模式的快捷键会显示「未设置」。
6. **UU 远程。** [RemoteControlPreferences.cs](./RemoteControlPreferences.cs) 用 `UuMainDesktop` 记录两个开关。`0` 是关闭，`1` 是运行期间先询问，`2` 是运行期间自动恢复。关闭「保持 UU 远程连接主桌面」后再打开，运行期间会先询问。临时用普通权限打开一次，原来的设置还在。
7. **ToDesk。** [ToDeskPreferences](./RemoteControlPreferences.cs) 单独用 `ToDeskMainDesktop` 保存「运行期间自动恢复（实验版）」。默认关闭，确认开启后写入 `1`。下次以管理员身份启动时直接沿用。这个开关和 UU 的两个开关互相独立。
8. **项目公告。** 点「我知道了」后，[UpdatePreferences.cs](./UpdatePreferences.cs) 会把这条公告的发布时间记在 `AcknowledgedProjectNotice` 里。点右上角关闭或按 Esc，下次打开应用时还能看到这条公告。公告过期后就不会再提醒您了。
9. **子会话助手。** [AssistantPreferences.cs](./AssistantPreferences.cs) 分别记录连接时要不要打开助手、允不允许在助手里恢复主桌面控制。

## 从「装饰」返回时，页面位置也会存到注册表里吗？

滚动位置只在[当前窗口](../UI/MainWindow/ParchmentPreviewForm.Settings.cs)里保留。返回高级设置、收起再展开侧栏，或者在内外侧栏之间切换，都能接着看原来的位置。如果在子页里缩小了窗口，返回时会让刚才的入口留在可见区域。关闭窗口后，这些位置就清空了。

## 那登录凭据和启动项呢？

Windows 账户密码保存在本机的 [Windows 凭据管理器](../../Sidetto.Windows/Platform/Windows/WindowsChildSessionCredentialStore.cs)。注册表里的 `CredentialConnectionGuide` 只记录[下次点连接时还要不要提醒您配置凭据](../Features/Credentials/CredentialConnectionGuide.cs)。

启动项的扫描结果和「启动时自动扫描」存在 `%LOCALAPPDATA%\Sidetto\StartupInventory`。升级后会保留您选的开关。第一次打开启动项页面时，如果只有旧版的扫描结果，就重新扫一遍。如果您想知道关掉某个启动项以后，原来的启动命令怎么恢复，见[子会话启动项](../Features/Startup/README.md)。

（PS：如果您准备加一个选项，可以参考 [PreviewPreferencesTests.cs](../../../tests/Sidetto.App.Tests/PreviewPreferencesTests.cs)，测试时给它传一个单独的注册表路径，这样自己平时用的配置就不会被改掉了。）

[返回桌面应用](../README.md) · [功能目录](../Features/README.md)
