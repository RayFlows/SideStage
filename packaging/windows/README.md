# 怎么打一个 Sidetto 安装包？

如果您只是想在自己的电脑上试装一下，装好 .NET 10 SDK 和 Inno Setup 6（6.5 及以上的 6.x 版本），在仓库根目录打开 PowerShell，运行：

```powershell
./packaging/windows/Build-Installer.ps1 -Version 0.0.1-alpha.1 -Iscc 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

这里的版本号是举例用的，`-Iscc` 换成您自己电脑上 `ISCC.exe` 的位置。第一次打包时脚本会下载并校验安装向导用的简体中文语言文件。

打完之后在 `artifacts/trials/installers/0.0.1-alpha.1/` 下面可以找到安装包。上面这条命令只打包，不安装，也不会上传。

**注意：** 试装包和正式版使用同一个安装标识。如果您电脑上本来就装了 SideStage 或 Sidetto，想测覆盖安装的话，建议用下面提到的隔离升级测试。

## 具体改哪里？

1. **改安装向导、默认安装位置、覆盖升级和卸载。** 看 [SideStage.iss](./SideStage.iss)。双击安装包时请求管理员权限的地方在 [SetupEntry.cs](./SetupEntry.cs)。
2. **改安装完之后文件夹里的东西。** [Build-Installer.ps1](./Build-Installer.ps1) 会分别打包主程序、子会话代理和更新器。[Test-PublishLayout.ps1](./Test-PublishLayout.ps1) 会检查打完之后的文件。字体和授权文件也会一起带上。
3. **改应用里的下载源和更新窗口。** 看[检查更新](../../src/SideStage.App/Features/Updates/README.md)。只想试一下新窗口的话，跑[窗口测试](../../tests/SideStage.App.FrameCheck/README.md)就可以了。

## 怎么测安装和更新？

1. [Test-UpgradeModes.ps1](./Test-UpgradeModes.ps1) 会用单独的安装标识和目录，测试全新安装、升级、重装、文件占用和降级。
2. [Test-UpdateHandoff.ps1](./Test-UpdateHandoff.ps1) 会用一个[测试程序](../../tests/UpdaterFixture/) 代替正在使用的 Sidetto，测试取消更新、安装和重新打开应用。加上 `-RenameToSidetto` 可以模拟从 SideStage 升到 Sidetto。两个版本的主程序都叫 `SideStage.exe`。
3. [Test-Installer.ps1](./Test-Installer.ps1) 可以拿两个实际的安装包测升级。`-Installer` 指定新包，`-PreviousInstaller` 指定旧包，另外还需要 `-Iscc` 和 `-Unpacker`（`innounp.exe`）。这种方式会单独生成安装标识、安装目录和快捷方式。只传一个安装包的方式留给没装过 Sidetto 的测试机。

（PS：上面举例的本地试装包没有配更新源。带更新源的版本还要校验发布清单的签名，具体参数见 [Build-Installer.ps1](./Build-Installer.ps1) 开头的说明。）

## 发了新版以后，CNB 怎么同步？

在 GitHub 发布或编辑发行版后，[同步 CNB 发行版](../../.github/workflows/cnb-release.yml) 会调用 [Sync-CnbRelease.ps1](./Sync-CnbRelease.ps1)。假如上传安装包的时候断了，脚本会先回去看一下草稿。已经传好、大小和 SHA-256 都对得上的附件可以继续用。遇到临时网络故障，每项传输最多再试两次。

补写更新日志时也可以在 GitHub Actions 里手动运行这个工作流，填上之前的标签。假如 CNB 那边已经发布了这个版本，脚本会从公开下载入口把附件读回来，全部核对通过后再同步说明。已经发布的附件会保留。

想在本机试一下，运行 `./packaging/windows/Test-CnbRelease.ps1` 和 `./packaging/windows/Test-CnbHome.ps1` 即可。这两项测试都在本机完成。

[返回源码目录](../../src/README.md) · [各版本更新日志](../../docs/releases/)
