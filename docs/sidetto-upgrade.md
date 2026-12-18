# 从 SideStage 升级到 Sidetto

## 已经叫 Sidetto 了，为什么下载的安装包还叫 SideStage？

假如您装了 `v0.3.0-beta.2`，又关掉了「接受测试版更新推送」，现在能检查到哪个版本？

这个版本的更新器只认 `SideStage-版本号-Setup-x64.exe`。如果直接发布 `Sidetto-0.3.0-Setup-x64.exe`，它会跳过这个安装包。旧的正式版 `v0.2.2` 比您正在用的测试版还低，`v0.3.0-beta.5` 又在您关掉的测试版推送里，最后看到的就是「未发现可用的新版本」。

从 `v0.3.0-beta.6` 开始，窗口、安装向导和快捷方式都叫 Sidetto。安装包和程序文件暂时沿用 SideStage 的名字。`v0.3.0` 正式版也计划沿用这套命名。这样关掉测试版推送的用户可以等到正式版再直接更新。

## 旧版实际会选哪个包？

2026 年 12 月 18 日，用 7 个已发布标签里的 `ReleaseUpdateFeed.cs` 做了 42 组离线检查。模拟的 GitHub 和 CNB 都保留了 `SideStage v0.2.2` 和 `SideStage v0.3.0-beta.5`，再分别放入下面三种组合。每组都测了接受和关闭测试版推送两种情况。表里的名字指安装包的文件名前缀，版本组合仅用于测试。

| 现在用的版本 | 直接发布 Sidetto 0.3.0 | 先发布 SideStage 0.3.0 | 保留 SideStage 0.3.0，再发布 Sidetto 0.3.1 |
| --- | --- | --- | --- |
| 0.2.1 | 开启时收到 beta.5，关闭时收到 0.2.2 | SideStage 0.3.0 | SideStage 0.3.0 |
| 0.2.2 | Sidetto 0.3.0 | SideStage 0.3.0 | Sidetto 0.3.1 |
| 0.3.0-beta.1、beta.2 | 开启时收到 beta.5，关闭时没有更新 | SideStage 0.3.0 | SideStage 0.3.0 |
| 0.3.0-beta.3 至 beta.5 | Sidetto 0.3.0 | SideStage 0.3.0 | Sidetto 0.3.1 |

这里测的是两个旧仓库地址都可用时，检查更新这一步选中了哪一版。以后调整仓库地址，还要用旧版确认能查到版本、下载附件并完成安装，同时核对 [CNB 同步工作流](../.github/workflows/cnb-release.yml)里的仓库名。`v0.3.0-beta.6` 起可以通过[签名清单](../packaging/feed/README.md)指定两个下载源，之前的版本仍直接查发行库。

## 更名后哪些地方还保留了 SideStage？

1. **应用内更新。** [主程序](../src/SideStage.App/Features/Updates/DesktopRestart.cs)会核对安装路径和文件名，[更新器](../src/SideStage.Updater/Program.cs)兼容 `SideStage.exe` 和 `Sidetto.exe`。启动新版时使用安装包对应的程序名。
2. **覆盖安装。** 保留 [Inno Setup 的 AppId](../packaging/windows/SideStage.iss)、用户原来的安装目录和更新签名公钥。用实际的新旧安装包检查开始菜单、桌面快捷方式、程序列表和卸载入口，确认没有启动残留的旧程序。
3. **原来的设置。** 核对 [Windows 用户设置](../src/SideStage.App/Settings/README.md)、凭据管理器的[保存项名称](../src/SideStage.Windows/Platform/Windows/WindowsChildSessionCredentialStore.cs)和子会话启动项。升级后试一下连接、修改设置、关掉再打开和卸载时恢复启动项。
4. **两个下载源。** [打包](../packaging/windows/Build-Installer.ps1)生成 `SideStage-` 开头的安装包。安装目录下的三个入口是 `SideStage.exe`、`SideStage.SessionAgent.exe` 和 `SideStage.Updater.exe`。[镜像附件](../packaging/windows/Sync-CnbRelease.ps1)和[国内首页](../packaging/windows/Sync-CnbHome.ps1)根据各自标签下实际发布的文件生成下载地址。
5. **老版本的入口。** 用仍只认原仓库地址的客户端确认可以拿到过渡版，再验证过渡版能从两个源找到更名后的安装包。一个标签留一份安装包、一份对应的校验清单和签名。

## 已经试过哪些升级？

1. [隔离安装测试](../packaging/windows/Test-Installer.ps1)用实际发行包里的程序测了 `v0.3.0-beta.4` 升到 `v0.3.0-beta.5`。另外从 `v0.2.2` 和 `v0.3.0-beta.5` 分别升到 `v0.3.0` 的离线试装包，安装器都识别为更新。三次测试都通过了首次安装、重装、覆盖升级和卸载时恢复测试启动项的检查。
2. 早期方案也试过让安装包和主程序一起改名。从 `SideStage v0.2.2` 发行包和 `SideStage v0.3.0` 离线试装包分别升级到 `Sidetto v0.3.1` 离线试装包，都能打开 `Sidetto.exe`。上表里有几版用户查不到这种文件名的更新，所以这次保留了原来的文件名。
3. [Test-UpdateHandoff.ps1](../packaging/windows/Test-UpdateHandoff.ps1) 用测试宿主分别模拟从 SideStage 升级到 Sidetto 和从 Sidetto 继续升级。两次都通过了文件占用、取消安装和重启检查，安装完成后都打开了 `SideStage.exe`。
4. 2026 年 12 月 19 日，分别用 `v0.2.2` 和 `v0.3.0-beta.5` 发行包里的程序做了隔离升级测试。升到 `v0.3.0-beta.6` 后，开始菜单和桌面上的 Sidetto 都指向原目录里的 `SideStage.exe`。首次安装、首页启动、代理握手、同版重装和卸载时恢复测试启动项的检查都通过了。重装时还单独检查了用户后来创建的 `SideStage.lnk`，这个快捷方式会保留。
