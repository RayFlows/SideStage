# 从 SideStage 升级到 Sidetto

## 为什么建议 v0.3.0 先沿用 SideStage？

假如您装了 `v0.3.0-beta.2`，又关掉了「接受测试版更新推送」，现在能检查到哪个版本？

这个版本的更新器只认 `SideStage-版本号-Setup-x64.exe`。如果直接发布 `Sidetto-0.3.0-Setup-x64.exe`，它会跳过这个安装包。旧的正式版 `v0.2.2` 比您正在用的测试版还低，`v0.3.0-beta.5` 又在您关掉的测试版推送里，最后看到的就是「未发现可用的新版本」。

建议在原来的两个仓库先发 `SideStage-0.3.0-Setup-x64.exe`，保留这个版本的下载地址。等下一版更名时，老用户可以先升到 `v0.3.0`，再通过应用内更新安装 Sidetto。

## 旧版实际会选哪个包？

2026 年 12 月 18 日，用 7 个已发布标签里的 `ReleaseUpdateFeed.cs` 做了 42 组离线检查。模拟的 GitHub 和 CNB 都保留了 `SideStage v0.2.2` 和 `SideStage v0.3.0-beta.5`，再分别放入下面三种组合。每组都测了接受和关闭测试版推送两种情况。

| 现在用的版本 | 直接发布 Sidetto 0.3.0 | 先发布 SideStage 0.3.0 | 保留 SideStage 0.3.0，再发布 Sidetto 0.3.1 |
| --- | --- | --- | --- |
| 0.2.1 | 开启时收到 beta.5，关闭时收到 0.2.2 | SideStage 0.3.0 | SideStage 0.3.0 |
| 0.2.2 | Sidetto 0.3.0 | SideStage 0.3.0 | Sidetto 0.3.1 |
| 0.3.0-beta.1、beta.2 | 开启时收到 beta.5，关闭时没有更新 | SideStage 0.3.0 | SideStage 0.3.0 |
| 0.3.0-beta.3 至 beta.5 | Sidetto 0.3.0 | SideStage 0.3.0 | Sidetto 0.3.1 |

表里 `0.3.1` 是为了举例。这里测的是两个旧仓库地址都可用时，检查更新这一步选中了哪一版。下载和安装还要单独验收。仓库改名后旧地址能否继续访问，也需要单独确认。

## 更名前还有哪些地方要试？

1. **安装一次，再更新一次。** [更新器](../src/SideStage.Updater/Program.cs)已经可以从 `SideStage.exe` 交接到 `Sidetto.exe`，但现在校验发起更新的主程序时仍只认 `SideStage.exe`。更名版要同时验证从 Sidetto 升到下一版 Sidetto，保留对主程序路径和文件名的检查。
2. **覆盖安装。** 保留 [Inno Setup 的 AppId](../packaging/windows/SideStage.iss)、用户原来的安装目录和更新签名公钥。用实际的新旧安装包检查开始菜单、桌面快捷方式、程序列表和卸载入口，确认没有启动残留的旧程序。
3. **原来的设置。** 核对 [Windows 用户设置](../src/SideStage.App/Settings/README.md)、凭据管理器的[保存项名称](../src/SideStage.Windows/Platform/Windows/WindowsChildSessionCredentialStore.cs)和子会话启动项。升级后试一下连接、修改设置、关掉再打开和卸载时恢复启动项。
4. **两个下载源。** [打包](../packaging/windows/Build-Installer.ps1)、[镜像附件](../packaging/windows/Sync-CnbRelease.ps1)和[国内首页](../packaging/windows/Sync-CnbHome.ps1)目前都用 `SideStage-` 拼文件名。新旧版本各测一次，特别是正式版和测试版用不同名称的时候，两个下载按钮要分别指向对应的文件。补写旧版说明也要能找到旧的附件。
5. **老版本的入口。** 用仍只认原仓库地址的客户端确认可以拿到过渡版，再验证过渡版能从两个源找到更名后的安装包。一个标签留一份安装包、一份对应的校验清单和签名。

## 已经试过哪些升级？

1. [隔离安装测试](../packaging/windows/Test-Installer.ps1)用实际发行包里的程序测了 `v0.3.0-beta.4` 升到 `v0.3.0-beta.5`。另外从 `v0.2.2` 和 `v0.3.0-beta.5` 分别升到 `v0.3.0` 的离线试装包，安装器都识别为更新。三次测试都通过了首次安装、重装、覆盖升级和卸载时恢复测试启动项的检查。
2. [Test-UpdateHandoff.ps1](../packaging/windows/Test-UpdateHandoff.ps1) 的 `-RenameToSidetto` 场景用测试程序验证了文件占用、取消安装和重启入口。安装完成后启动了 `Sidetto.exe`。完整的 Sidetto 安装包还需要按上面的步骤实测。
