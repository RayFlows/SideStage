# 怎么打一个 Sidetto 安装包？

如果您只是想在自己的电脑上试装一下，装好 .NET 10 SDK 和 Inno Setup 6（6.5 及以上的 6.x 版本），在仓库根目录打开 PowerShell，运行：

```powershell
./packaging/windows/Build-Installer.ps1 -Version 0.0.1-alpha.1 -Iscc 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
```

这里的版本号是举例用的，`-Iscc` 换成您自己电脑上 `ISCC.exe` 的位置。第一次打包时脚本会下载并校验安装向导用的简体中文语言文件。

打完之后在 `artifacts/trials/installers/0.0.1-alpha.1/` 下面可以找到安装包。上面这条命令只打包，不安装，也不会上传。

**注意：** 试装包和正式版使用同一个安装标识。如果您电脑上本来就装了 SideStage 或 Sidetto，想测覆盖安装的话，建议用下面提到的隔离升级测试。

## 具体改哪里？

1. **改安装向导、默认安装位置、覆盖升级和卸载。** 看 [Sidetto.iss](./Sidetto.iss)。双击安装包时请求管理员权限的地方在 [SetupEntry.cs](./SetupEntry.cs)。
2. **改安装完之后文件夹里的东西。** [Build-Installer.ps1](./Build-Installer.ps1) 会分别打包主程序、子会话代理和更新器。[Test-PublishLayout.ps1](./Test-PublishLayout.ps1) 会检查打完之后的文件。字体和授权文件也会一起带上。
3. **改应用里的下载源和更新窗口。** 看[检查更新](../../src/Sidetto.App/Features/Updates/README.md)。只想试一下新窗口的话，跑[窗口测试](../../tests/Sidetto.App.FrameCheck/README.md)就可以了。

## 怎么测安装和更新？

1. [Test-UpgradeModes.ps1](./Test-UpgradeModes.ps1) 会用单独的安装标识和目录，测试全新安装、升级、重装、文件占用和降级。
2. [Test-UpdateHandoff.ps1](./Test-UpdateHandoff.ps1) 会用一个[测试程序](../../tests/UpdaterFixture/) 代替正在使用的 Sidetto，测试取消更新、安装和重新打开应用。加上 `-RenameToSidetto` 可以模拟从 SideStage 升到 Sidetto。两个版本的主程序都叫 `SideStage.exe`。
3. [Test-Installer.ps1](./Test-Installer.ps1) 可以拿两个实际的安装包测升级。`-Installer` 指定新包，`-PreviousInstaller` 指定旧包，另外还需要 `-Iscc` 和 `-Unpacker`（`innounp.exe`）。这种方式会单独生成安装标识、安装目录和快捷方式。首页由同一份源码编译的[验收程序](../../tests/Sidetto.App.FrameCheck/StartupUninstallFixture.cs)打开，使用临时设置和凭据目标名。只传一个安装包时会启动实际安装的主程序，迁移当前账户的旧数据，这种方式留给干净的测试机。

（PS：上面举例的本地试装包没有配更新源。带更新源的版本还要校验发布清单的签名，具体参数见 [Build-Installer.ps1](./Build-Installer.ps1) 开头的说明。）

## 打包后怎么核对安装文件？

安装包旁边会有一份[安装文件清单](./New-InstallManifest.ps1)。联网发行包用更新证书签名，文件叫 `install-manifest.json`。试装包用 `install-manifest.unsigned.json`，只在本地核对。两个版本都保留原来的 `SHA256SUMS.txt` 格式，旧版还要用它来检查安装包。

下面这条命令会解开本机刚打好的试装包，核对主程序、子会话代理、更新器、字体和授权文件的相对路径、大小和 SHA-256，测试结束后清理临时目录。`-Unpacker` 填本机 `innounp.exe` 的位置。

```powershell
./packaging/windows/Test-InstallManifest.ps1 `
    -Installer ./artifacts/trials/installers/0.0.1-alpha.1/SideStage-0.0.1-alpha.1-Setup-x64.exe `
    -Unpacker 'C:\Tools\innounp.exe'
```

核对联网发行包时换成 `artifacts/releases/` 里的安装包，再加 `-PublicKey` 指定本地保存的发行公钥 `public.pem`。通过后将清单[单独存档到站点](../feed/README.md#安装文件清单怎么留)。GitHub 和 CNB 上的安装包、校验文件和签名仍按原来的方式同步。

## 发了新版以后，CNB 怎么同步？

在 GitHub 发布或编辑发行版后，[同步 CNB 发行版](../../.github/workflows/cnb-release.yml) 会调用 [Sync-CnbRelease.ps1](./Sync-CnbRelease.ps1)。假如上传安装包的时候断了，脚本会先回去看一下草稿。已经传好、大小和 SHA-256 都对得上的附件可以继续用。遇到临时网络故障，每项传输最多再试两次。

补写更新日志时也可以在 GitHub Actions 里手动运行这个工作流，填上之前的标签。假如 CNB 那边已经发布了这个版本，脚本会从公开下载入口把附件读回来，全部核对通过后再同步说明。已经发布的附件会保留。

想在本机试一下，运行 `./packaging/windows/Test-CnbRelease.ps1` 和 `./packaging/windows/Test-CnbHome.ps1` 即可。这两项测试都在本机完成。

如果想知道旧版还能不能从原来的 CNB 地址下载，可以在仓库根目录运行下面这条命令。`-CheckOnly` 会从 GitHub 和 CNB 分别下载一次安装包、校验清单和签名，逐个文件比对，不需要 CNB 令牌，也不会上传文件。

```powershell
./packaging/windows/Sync-CnbRelease.ps1 -CheckOnly -Tag v0.3.0-beta.6 -GitHubRepository RayFlows/SideStage -CnbRepository fouramstage/SideStage
```

检查时请把 `-GitHubRepository` 换成现在的 GitHub 仓库名，`-CnbRepository` 填您想验证的国内源。旧版检查更新时不会自动跟随仓库跳转，所以这条命令会先按旧版的方式读 CNB 发行列表。下载附件时可以跟随 CDN 跳转。

## GitHub 和 CNB 要一起改名吗？

可以分开改。GitHub 叫 `RayFlows/SideStage` 或 `RayFlows/Sidetto` 时，打包和同步默认都用 `fouramstage/SideStage`。国内下载首页跟着正式版的产品名走，下载链接跟着实际上传的附件名走。

**直接在 CNB 改了仓库名怎么办？** 我们[试了一次](../../docs/sidetto-upgrade.md#如果把-cnb-的仓库直接改名呢)，改名后两个地址指向同一个仓库。这种情况下，把 `CNB_REPOSITORY` 设为改名后的仓库路径，保持 `CNB_DUAL_PUBLISH` 关闭。打包和签名清单用新路径，发完新版后用上面的 `-CheckOnly` 从旧路径再检查一次。

1. **保留旧的国内源。** 只改 GitHub 仓库名时，打包用 `-UpdateRepository RayFlows/Sidetto`，生成[签名清单](../feed/README.md)时用 `-Github RayFlows/Sidetto`。工作流会读取当前的 GitHub 仓库名。
2. **同时维护两个国内源。** 假如另建了 `fouramstage/Sidetto`，新仓库留空，给同步令牌配置对应的写入权限。等工作流合入默认分支后，在 GitHub Actions 的仓库变量里设置 `CNB_DUAL_PUBLISH=true`。官方仓库会分别向 `fouramstage/SideStage` 和 `fouramstage/Sidetto` 同步同一份发行版。这时 `CNB_REPOSITORY` 暂时不起作用。手动运行工作流可以补齐已有的正式版和测试版。
3. **切换国内下载地址。** 两个仓库都能匿名下载、校验通过后，打包时用 `-CnbRepository fouramstage/Sidetto`，生成签名清单时用 `-Cnb fouramstage/Sidetto`。继续给旧版同步更新的原因见[升级测试](../../docs/sidetto-upgrade.md)。只保留新源时，先设置 `CNB_REPOSITORY=fouramstage/Sidetto`，再关闭 `CNB_DUAL_PUBLISH`。

[返回源码目录](../../src/README.md) · [各版本更新日志](../../docs/releases/)
