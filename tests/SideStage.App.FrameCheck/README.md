# 怎么测 SideStage 的窗口？

比如您刚改了高级设置，想看看字号调大以后文字会不会被挡住，或者侧栏展开后快速把窗口拉大还会不会闪，可以单独跑下面这几项。

**注意：** 测试会打开窗口、移动鼠标、按快捷键，有些还会读取测试窗口在屏幕上实际显示的画面。麻烦先把会锁住鼠标的游戏切到后台，等测试跑完再用键鼠。

在仓库根目录打开 PowerShell 7，运行：

```powershell
dotnet build SideStage.slnx -c Release
./tests/SideStage.App.FrameCheck/Test-Desktop.ps1 -Case drawer-layout,settings,horizontal,drawer-jump
```

想把本机窗口的测试都跑一遍，去掉 `-Case` 和后面的几个名字即可。[Test-Desktop.ps1](./Test-Desktop.ps1) 里的这些测试都不会登录子会话。

## 其他几项是测什么的？

1. **首页、侧栏和字号。** `home-layout`、`drawer-layout`、`dpi-cycle`。如果遇到某个字号才出现的问题，建议再把 Windows 调到对应的字号试一次。
2. **快捷键和鼠标。** `settings-hotkey` 会实际按快捷键打开设置，`window-mouse-capture` 会检查按住 Alt、把鼠标移出去再移回来的情况。`shortcut-feedback` 会对照开启观看模式前后的标题栏，再连续切换 32 次，看看提示会不会叠在一起。
3. **窗口拖动。** `horizontal` 会分别从左右两边拖动，展开侧栏后再测一次拖边和直接修改窗口宽度。`drawer-jump` 测从小窗口一下子拉到很大。`connected-resize` 会模拟连接成功后的窗口。
4. **检查更新。** `update-window` 看更新窗口和下载进度，`check-update-entries` 分别从启动检查和手动检查进入。直接运行验收程序时，可以传入 `--check-update-entries --background`，检查最小化期间收到结果、返回窗口时弹出提示，以及取消提示后手动查看的情况。这两项用验收线程的活动窗口判断焦点。测试用的版本信息在本机提供。
5. **记住上次的设置。** `drawer-memory` 会把窗口缩到最小，滚动到装饰、远程连接与主桌面、全局快捷键设置、登录凭据和子会话启动项，看看返回以后页面还在不在原处。`preview-preferences` 会换一个窗口，看看之前填的自定义分辨率、画面缩放、静音和游戏鼠标开关有没有保留。
6. **远程连接与主桌面。** `uu-settings` 在测试窗口里切换普通权限、未知权限和管理员权限，核对两组开关、应用图标和三角提示。再开一个窗口，看看点进这个页面之前，上次选的设置有没有生效。这个用例不用安装 UU。`dpi-cycle` 会检查不同缩放比例下图标和标题有没有挤到一起。

7. **保存登录凭据。** `credential-save` 会模拟密码输错、账户锁定和验证通过，看看连点保存会提交几次，输错后之前保存的凭据还在不在，以及验证期间关掉侧栏会怎么样。测试用单独的凭据条目，验证结果由测试程序提供。

## 怎么看结果？

每次运行都会在 `artifacts/checks/desktop/` 下面新建一个文件夹，具体路径会在开始的时候打印出来。`results.csv` 里 `ExitCode` 为 `0` 的就是通过了，其他情况可以打开同名的 `.log` 看一下。有截图的项目，图片也在这个文件夹里。

如果某一项卡住了，脚本默认等 90 秒，超时会结束这一项的测试进程，记为 `124`，接着跑下一项。

## 那已经连进子会话之后呢？

下面这几项会**实际连接本机子会话**，登录时可能会把您平时的启动项也打开。测试前请先确认这台电脑上没有正在用的子会话或脚本。

1. `--live-audio` 会切换声音并重连，见 [AudioReconnectCheck.cs](./AudioReconnectCheck.cs)。
2. `--live-adaptive-size`、`--live-resize`、`--live-drawer-jump` 分别测真实画面的自适应、拖边和侧栏展开后快速放大，见 [ConnectedResizeCheck.cs](./ConnectedResizeCheck.cs)。
3. `--live-input-switch` 需要本机已有一个断开的子会话，并且已保存登录凭据。它会连回这个子会话，切换游戏鼠标模式、改快捷键，再断开连接，见 [LiveInputSwitchCheck.cs](./LiveInputSwitchCheck.cs)。
4. `--live-watch` 会用本机保存的凭据连接子会话，在里面打开一个显示色块的测试窗口。中间的色块一直变色，另外四块分别记录 F8、滚轮、鼠标右键和左键的次数。打开观看模式后，中间的色块还会继续变色，其他四块的次数应该保持不变。测试还会在收起高级设置后马上按快捷键切换游戏鼠标，看看按键会不会传到里面的应用。最后会测一下最大化、最小化和断开后重连，关掉色块窗口，断开连接，保留子会话。见 [LiveWatchCheck.cs](./LiveWatchCheck.cs)。
5. `--live-uu` 会连回指定的已断开子会话，核对 UU 串流是否在主桌面，再主动断开并保留子会话。详见 [UuRecoveryCheck.cs](./UuRecoveryCheck.cs)。这项需要管理员权限和已保存的登录凭据。**假如 UU 串流在子会话里，恢复时会中断 UU 远控。** 建议人在电脑前、子会话里没有在跑任务时再测。

比如您已经有一个断开的子会话 3，先构建 Release，再用管理员权限打开 PowerShell。每次验收会用一个新的编号，结果和本次窗口的日志放在一起。

```powershell
$run = [guid]::NewGuid().ToString('N')
./tests/SideStage.App.FrameCheck/bin/Release/net10.0-windows/SideStage.App.FrameCheck.exe --live-uu 3 $run
Get-Content "$env:TEMP\SideStage.FrameCheck\$run\result.log"
```

比如已经有一个断开的子会话，编号是 2，可以在仓库根目录运行 `dotnet run --project tests/SideStage.App.FrameCheck -c Release -- --live-watch 2`。请把 `2` 换成您自己的子会话编号。还没有子会话时去掉编号即可。编号不符或子会话还连着的时候，测试会直接退出。

## 怎么看远控软件连到了哪个桌面？

比如您想试一下向日葵或者 ToDesk，先在主桌面打开一个空白记事本，写上「主桌面」。登录子会话后，在里面也打开一个，写上「子会话」。用手机连回电脑，看看能看到哪一个。建议人在电脑前，两个桌面都没有正在跑的任务时再试。

| 操作 | 手机上看什么 |
| --- | --- |
| 登录子会话之前先连一次远控 | 能否看到「主桌面」，记下电脑主屏的分辨率和刷新率 |
| 保持远控连接，登录子会话 | 画面有没有切换，远控有没有断开 |
| 保持 SideStage 连接，只在手机上断开再连 | 重新连上后看到哪个桌面，软件里能否直接选另一个 |
| 在 SideStage 里点「断开连接」，手机再连一次 | 看到「主桌面」、停在原来的画面，还是一直在连接 |
| 在 SideStage 里重新连回刚才的子会话 | 手机画面有没有恢复，电脑主屏的分辨率和刷新率有没有变化 |

记一下 Windows 版本、两端远控软件的版本和每一步看到的画面。假如有「切换桌面」之类的选项，先记下默认选中了哪个，再试一下手动切换。上面的 `--live-uu` 只测 UU 远程。

具体参数在 [Program.cs](./Program.cs) 里。新增一个本机窗口测试时，在这里接上入口，再把场景名加到 `Test-Desktop.ps1` 里即可。需要真实登录的测试单独运行。

[返回测试目录](../README.md) · [主窗口相关代码](../../src/SideStage.App/UI/README.md)
