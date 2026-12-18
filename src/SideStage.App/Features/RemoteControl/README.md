# 手机怎么又连到子会话里去了？

在 [Issue #23](https://github.com/RayFlows/SideStage/issues/23) 里，有用户用 UU 远程连回电脑，看到的是子会话。我们在本机试了一下，断开 Sidetto 后手机一直在转圈，点一下连接，手机又能看到了。前后负责给手机传画面的 UU 串流进程一直在同一个子会话里。

## 什么时候会断开 Sidetto？

打开「高级设置」，在 Sidetto 栏目里点「远程连接与主桌面」就能找到「UU 远程」。[这里的两个开关](../../UI/MainWindow/ParchmentPreviewForm.RemoteControl.cs)默认都关闭。打开「保持 UU 远程连接主桌面」后，[RemoteControlCoordinator.cs](./RemoteControlCoordinator.cs) 会按您刚才点的按钮决定接下来做什么。

| 您刚才做了什么 | 如果 UU 串流在这个子会话里 |
| --- | --- |
| 登录新的子会话 | 等 Windows 登录完成，短暂断开，恢复串流后连回原来的子会话。 |
| 连接一个已经断开的子会话 | 先恢复串流，再连一次。 |
| 点了「断开连接」 | 等 RDP 和 Windows 都确认断开后再恢复串流，处理完保持断开。 |
| 已经连了一段时间，UU 又切了过去 | 默认先询问。点「稍后处理」可以继续用，之后在「UU 远程」里点「恢复主桌面串流…」。开了「运行期间自动恢复」就直接尝试一次。 |

举个例子，假如您在子会话里跑着任务，这时 UU 更新了，您又选了自动恢复，RDP 短暂断开的这几秒就可能影响到任务。只想在自己点连接和断开时处理的话，开第一个就好。

## 怎么确定是这个 UU 进程？

[UuRemoteProvider.cs](./Providers/UuRemoteProvider.cs) 从正在运行的 `GameViewerService` 查到它的安装目录，再核对它启动的 `bin\GameViewerServer.exe`、两个程序的[数字签名](./Providers/UuPublisher.cs)和会话编号。平时约每 5 秒看一次。准备恢复时会再查一次，碰到两个同名进程、原进程已经退出或目标改变时就停在这一步。

RDP 断开后，Sidetto 只结束确认过的那一个子会话串流进程，等 UU 后台服务自己重建串流。恢复失败也会尝试接回刚刚临时断开的预览。期间如果您点了断开，或者确认注销、关闭窗口、安装更新，就取消待执行的重连。

## 手机重新连上后，电脑的分辨率也变了？

比如您电脑的主屏是 2560 × 1440，子会话用的是 1920 × 1080。UU 刚回到主桌面时一切正常，过了一会儿您用手机重新连上去，电脑的主屏也跟着变成了 1920 × 1080。

[UuDisplayRecovery.cs](./UuDisplayRecovery.cs) 会在恢复前记下主屏的分辨率和刷新率。UU 回到主桌面后的两分钟内，如果主屏变成了子会话的分辨率，Sidetto 会核对原来的显示器、会话和 UU 串流进程，再请 [Windows](./WindowsPrimaryDisplay.cs) 临时还原一次主屏的显示模式。处理结果可以在活动日志里看到。

Windows 发来的显示变化通知里没有写是哪个应用改的。假如您刚好在这两分钟里自己把主屏调到了子会话的分辨率，也可能触发这次还原。换了主屏、转了屏幕方向或者调到其他分辨率，就保留您现在的设置。

## 如果要加其他远控软件呢？

我们也试了向日葵和 ToDesk。向日葵在这台电脑上能直接看到主桌面。ToDesk 每次从手机连回来时，看到的桌面和当时子会话有没有连接有关。具体步骤和结果见[手机端实测记录](../../../../tests/SideStage.App.FrameCheck/README.md#怎么看远控软件连到了哪个桌面)。

先试一下手机选到的是哪个桌面，软件本身能不能切回来。每款软件怎么识别串流、怎么切换桌面，可以在 [Providers](./Providers/) 里单独实现 [IRemoteControlProvider](./IRemoteControlProvider.cs)。如果软件能直接选主桌面，就可以省去这次 RDP 断开。现在窗口里只接了 UU。要在同一页加一组开关，可以看 [AddRemoteSettings](../../UI/MainWindow/ParchmentPreviewForm.RemoteSettings.cs)。

[流程测试](../../../../tests/SideStage.App.Tests/RemoteControlTests.cs)用的是模拟的两个桌面。实际连接本机子会话的步骤见[窗口验收](../../../../tests/SideStage.App.FrameCheck/README.md)。

[返回功能目录](../README.md) · [开关保存在哪儿](../../Settings/README.md)
