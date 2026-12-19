# 检查更新

您在 Sidetto 里能看到的更新窗口、更新内容、下载源、进度条都在这个文件夹里。点了「安装并重启」之后，还有一个单独的 [SideStage.Updater.exe](../../../Sidetto.Updater/Program.cs) 负责等主程序退出，再运行安装包。

## 项目公告和更新有什么关系？

[SignedProjectFeed.cs](./SignedProjectFeed.cs) 分开读取公告和更新。官方联网版每次启动检查一次公告，等主窗口回到前台并断开连接后才提示。点「我知道了」会在本机保存已读时间，直接关窗下次还可以看到。关闭启动检查更新或跳过某个版本，都不会影响项目公告。

检查更新时同时读取版本清单和[兼容规则](./UpdateCompatibility.cs)。假如您正在用的版本需要先升到过渡版，这次只会看到过渡版。其他情况下先看清单里有没有符合当前渠道的新版本，没有就检查两个发行库。暂停推送的版本会在这两处一起过滤掉。生成清单和部署站点的步骤见[公告和版本清单](../../../../packaging/feed/README.md)。

## 从发现新版本到重新打开 Sidetto，中间做了什么？

1. [ReleaseUpdateFeed.cs](./ReleaseUpdateFeed.cs) 查找可用的新版本。用户有没有勾选「接受测试版更新推送」、之前跳过了哪个版本，可以看 [UpdatePreferences.cs](../../Settings/UpdatePreferences.cs)。
2. [ReleaseUpdateWindow.cs](./ReleaseUpdateWindow.cs) 显示更新内容和下载来源。选好来源以后，[UpdateDownload.cs](./UpdateDownload.cs) 会检查发布清单的签名，再核对下载下来的安装包和清单里的 SHA-256 是否一致。
3. **下载完成之后，您还可以继续用 Sidetto。** 点了安装，主窗口才会通过 [UpdateHandoff.cs](./UpdateHandoff.cs) 启动更新器。如果这个窗口还连着子会话，会先问您要不要「断开连接并更新」。
4. 确认之后，[UpdateDisconnect.cs](./UpdateDisconnect.cs) 取消待处理的音频重连，等 RDP 断开。主窗口关闭后，更新器收到安装通知，等原进程退出，再调用[安装程序](../../../../packaging/windows/Sidetto.iss)。子会话会保留。

## Q&A

1. **Q：我已经跳过这个版本了，怎么还能检查到更新？**\
   **A：** 「跳过」只管启动时的自动提示。您自己点「立即检查更新」还是可以看到这个版本，具体判断在 [CheckUpdatesAsync](../../UI/MainWindow/ParchmentPreviewForm.Updates.cs)。

2. **Q：我从源码跑起来的 Sidetto，检查更新怎么是灰的？**\
   **A：** 默认本地构建没有配置发布仓库。想改更新窗口的排版，可以先跑[窗口测试](../../../../tests/Sidetto.App.FrameCheck/README.md)里的 `update-window`。想看自动和手动两个入口，跑 `check-update-entries` 即可。

3. **GitHub 已经发了新版，为什么我还没收到更新？**\
   假如您勾选了「接受测试版更新推送」，GitHub 刚发了 beta.4，CNB 还在同步，这时候启动 Sidetto 不会弹窗，点「立即检查更新」也会显示「未发现可用的新版本」。等两边的 beta.4、安装包、校验清单和签名都同步好了，再检查就能看到两个下载来源了。如果您只接收正式版，测试版同步到哪一步都不影响您检查正式版。

4. **下载到一半断了会怎么样？**\
   假如网络中断，窗口会自动换到另一个提供同一安装包的源，重新下载一次。只有一个源时就在原来的源重试一次。您之前选的下载源会保留。点了「取消下载」，或者签名、文件校验没通过，就会停下来。

[返回功能目录](../README.md) · [打包和安装测试](../../../../packaging/windows/README.md)
