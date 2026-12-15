# SideStage 的设置存在哪儿？

如果您把窗口拉大，改了分辨率，又把子会话静音了，关掉 SideStage 再打开，这几个设置还会保留。它们都存在当前 Windows 账户的注册表里，位置是 `HKEY_CURRENT_USER\Software\SideStage`。

## 具体是哪一项？

1. **画面、声音和快捷键。** [PreviewPreferences.cs](./PreviewPreferences.cs) 里有 `PreviewResolution`、`PreviewScaling`、`PreviewKeepAspect`、`PreviewMuted` 和 `OpenSettingsHotkey`。分辨率除了宽高还会记一下您选的是「自定义」还是预设，所以自己填了 1920 × 1080，下次打开依然可以直接改数字。
2. **窗口大小。** [WindowSizeMemory.cs](./WindowSizeMemory.cs) 负责记住窗口大小，默认窗口和旧版窗口用的值名分别是 `WindowSize` 和 `ClassicWindowSize`。
3. **远程断开后接回主桌面。** [RecoveryPreferences.cs](./RecoveryPreferences.cs) 记录您上次选了什么。这次打开应用有没有管理员权限，由[主窗口](../UI/MainWindow/ParchmentPreviewForm.Recovery.cs)另外检查。
4. **检查更新。** [UpdatePreferences.cs](./UpdatePreferences.cs) 里分别记录启动时检查更新、接收测试版和跳过的版本。

## 那登录凭据和启动项呢？

Windows 账户密码保存在本机的 [Windows 凭据管理器](../../SideStage.Windows/Platform/Windows/WindowsChildSessionCredentialStore.cs)。注册表里的 `CredentialConnectionGuide` 只记录[下次点连接时还要不要提醒您配置凭据](../Features/Credentials/CredentialConnectionGuide.cs)。

启动项的扫描结果和「启动时自动扫描」存在 `%LOCALAPPDATA%\SideStage\StartupInventory`。如果您想知道关掉某个启动项以后，原来的启动命令怎么恢复，见[子会话启动项](../Features/Startup/README.md)。

（PS：如果您准备加一个选项，可以参考 [PreviewPreferencesTests.cs](../../../tests/SideStage.App.Tests/PreviewPreferencesTests.cs)，测试时给它传一个单独的注册表路径，这样自己平时用的配置就不会被改掉了。）

[返回桌面应用](../README.md) · [功能目录](../Features/README.md)
