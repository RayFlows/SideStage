# 手机怎么又连到子会话里去了？

在 [Issue #23](https://github.com/RayFlows/SideStage/issues/23) 里，有用户用 UU 远程连回电脑，看到的是子会话。我们在本机试了一下，断开 Sidetto 后手机一直在转圈，点一下连接，手机又能看到了。前后负责给手机传画面的 UU 串流进程一直在同一个子会话里。

## 什么时候会断开 Sidetto？

打开「高级设置」，在 Sidetto 栏目里点「远程连接与主桌面」就能找到「UU 远程」。[这里的两个开关](../../UI/MainWindow/ParchmentPreviewForm.RemoteControl.cs)默认都关闭。第一项关闭时，第二项保留在页面上，暂时无法打开。[使用说明](../../../../docs/remote-desktop.md#uu-远程)里列了三种选择。打开「保持 UU 远程连接主桌面」后，[RemoteControlCoordinator.cs](./RemoteControlCoordinator.cs) 会按下面的顺序检查。

| 您刚才做了什么 | 如果 UU 串流在这个子会话里 |
| --- | --- |
| 登录新的子会话 | 等 Windows 登录完成，短暂断开，恢复串流后连回原来的子会话。 |
| 连接一个已经断开的子会话 | 先恢复串流，再连一次。 |
| 点了「断开连接」 | 等 RDP 和 Windows 都确认断开后再恢复串流，处理完保持断开。 |
| 已经连了一段时间，UU 又切了过去 | 默认先询问。点「稍后处理」可以继续用，之后在「UU 远程」里点「恢复主桌面串流…」。开了「运行期间自动恢复」就直接尝试一次。 |

举个例子，假如您在子会话里跑着任务，这时 UU 更新了，您又选了自动恢复，RDP 短暂断开的这几秒就可能影响到任务。只想在自己点连接和断开时处理的话，开第一个就好。

## 怎么确定是这个 UU 进程？

[UuRemoteProvider.cs](./Providers/UuRemoteProvider.cs) 从正在运行的 `GameViewerService` 查到它的安装目录，再核对它启动的 `bin\GameViewerServer.exe`、两个程序的[数字签名](./Providers/RemotePublisher.cs)和会话编号。平时约每 5 秒看一次。准备恢复时会再查一次，碰到两个同名进程、原进程已经退出或目标改变时就停在这一步。

RDP 断开后，Sidetto 只结束确认过的那一个子会话串流进程，等 UU 后台服务自己重建串流。恢复失败也会尝试接回刚刚临时断开的预览。期间如果您点了断开，或者确认注销、关闭窗口、安装更新，就取消待执行的重连。

## 手机重新连上后，电脑的分辨率也变了？

比如您电脑的主屏是 2560 × 1440，子会话用的是 1920 × 1080。UU 刚回到主桌面时一切正常，过了一会儿您用手机重新连上去，电脑的主屏也跟着变成了 1920 × 1080。

[UuDisplayRecovery.cs](./UuDisplayRecovery.cs) 会在恢复前记下主屏的分辨率和刷新率。UU 回到主桌面后的两分钟内，如果主屏变成了子会话的分辨率，Sidetto 会核对原来的显示器、会话和 UU 串流进程，再请 [Windows](./WindowsPrimaryDisplay.cs) 临时还原一次主屏的显示模式。处理结果可以在活动日志里看到。

Windows 发来的显示变化通知里没有写是哪个应用改的。假如您刚好在这两分钟里自己把主屏调到了子会话的分辨率，也可能触发这次还原。换了主屏、转了屏幕方向或者调到其他分辨率，就保留您现在的设置。

## ToDesk 也要重启串流吗？

我们在本机试了一下，手机已经连到子会话时，在电脑主桌面的 Sidetto 里点「断开连接」，手机就直接回到了主桌面。保持 ToDesk 连接，再用 Sidetto 连回原来的子会话，手机仍然可以操作主桌面。整个过程都没动 ToDesk。下次手机重新发起远控时，仍可能看到子会话。

我们又对照了一下[手机画面和进程变化](../../../../docs/remote-streaming.md#todesk-切回主桌面时电脑上发生了什么)。主桌面平时就有一个 ToDesk 进程。子会话断开后，里面新增的那个进程先退出，过了一会儿 ToDesk 服务才在主桌面新建另一个进程。手机结束远控后，主桌面原来的进程还在。

打开 [ToDesk 的自动恢复](../../UI/MainWindow/ParchmentPreviewForm.ToDesk.cs)后，[ToDeskObserver.cs](./Providers/ToDeskObserver.cs) 约每 2 秒检查一次。只观察 `ToDesk_Service` 直接启动的同一安装目录下的 `ToDesk.exe`，核对签名，排除带 `--show` 的常驻窗口。出现多个候选进程时会跳过这次检查。这里使用的进程特征来自本机个人版 5.5.0.0，其他版本需要再测。

[RemoteControlCoordinator.cs](./RemoteControlCoordinator.cs) 里的 `RestoreToDeskAsync` 在两次观察到同一进程后断开预览，等同一个服务在主桌面新建远控进程。连续两次看到新进程，或者等待超时，就尝试连回原子会话。用户主动断开时取消重连。ToDesk 只有读取接口，整个流程都用不到 UU 的 `ReleaseAsync`。

连回后马上核对一次主桌面的进程，方便识别手机紧接着发起的下一次远控。如果 ToDesk 也跟着回到子会话，Sidetto 会保留当前连接，避免反复断开。重连的时机还要[用手机复测](../../../../tests/SideStage.App.FrameCheck/README.md#怎么看远控软件连到了哪个桌面)，看看主桌面新进程出现后，手机要等多久才能操作。

## 如果要加其他远控软件呢？

可以先试一下手机选到的是哪个桌面，软件本身能不能切回来。比如向日葵在这台电脑上能直接看到主桌面。要在同一页加一栏连接说明，可以看 [AddRemoteSettings](../../UI/MainWindow/ParchmentPreviewForm.RemoteSettings.cs)。UU 和 ToDesk 识别远控进程的代码在 [Providers](./Providers/) 里。

[流程测试](../../../../tests/SideStage.App.Tests/RemoteControlTests.cs)用的是模拟的两个桌面。实际连接本机子会话的步骤见[窗口验收](../../../../tests/SideStage.App.FrameCheck/README.md)。

[返回功能目录](../README.md) · [开关保存在哪儿](../../Settings/README.md)
