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
2. **快捷键和鼠标。** `settings-hotkey` 会实际按快捷键打开设置，`window-mouse-capture` 会检查按住 Alt、把鼠标移出去再移回来的情况。
3. **窗口拖动。** `horizontal` 会分别从左右两边拖动，展开侧栏后再测一次拖边和直接修改窗口宽度。`drawer-jump` 测从小窗口一下子拉到很大。`connected-resize` 会模拟连接成功后的窗口。
4. **检查更新。** `update-window` 看更新窗口和下载进度，`check-update-entries` 分别从启动检查和手动检查进入。测试用的版本信息在本机提供。

## 怎么看结果？

每次运行都会在 `artifacts/checks/desktop/` 下面新建一个文件夹，具体路径会在开始的时候打印出来。`results.csv` 里 `ExitCode` 为 `0` 的就是通过了，其他情况可以打开同名的 `.log` 看一下。有截图的项目，图片也在这个文件夹里。

如果某一项卡住了，脚本默认等 90 秒，超时会结束这一项的测试进程，记为 `124`，接着跑下一项。

## 那已经连进子会话之后呢？

下面这几项会**实际连接本机子会话**，登录时可能会把您平时的启动项也打开。测试前请先确认这台电脑上没有正在用的子会话或脚本。

1. `--live-audio` 会切换声音并重连，见 [AudioReconnectCheck.cs](./AudioReconnectCheck.cs)。
2. `--live-adaptive-size`、`--live-resize`、`--live-drawer-jump` 分别测真实画面的自适应、拖边和侧栏展开后快速放大，见 [ConnectedResizeCheck.cs](./ConnectedResizeCheck.cs)。
3. `--live-input-switch` 需要本机已有一个断开的子会话，并且已保存登录凭据。它会连回这个子会话，切换游戏鼠标模式、改快捷键，再断开连接，见 [LiveInputSwitchCheck.cs](./LiveInputSwitchCheck.cs)。

具体参数在 [Program.cs](./Program.cs) 里。新增一个本机窗口测试时，在这里接上入口，再把场景名加到 `Test-Desktop.ps1` 里即可。需要真实登录的测试单独运行。

[返回测试目录](../README.md) · [主窗口相关代码](../../src/SideStage.App/UI/README.md)
