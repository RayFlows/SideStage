# SideStage.Windows

如果您自己有一个 WinForms 应用，想把子会话放到其中一个页面里，可以引用 [SideStage.Windows.csproj](./SideStage.Windows.csproj)。我们自己的主窗口用的就是 [ChildSessionPreviewPanel](./RemoteDesktop/ChildSessionPreviewPanel.cs)。

## 怎么把画面放进自己的窗口？

比如您的窗口里有一个叫 `panel1` 的容器，在窗口初始化完成之后加上这个控件即可（需要引用 `SideStage.Windows.RemoteDesktop`）。

```csharp
var preview = new ChildSessionPreviewPanel(ChildSessionPreviewSettings.Default)
{
    Dock = DockStyle.Fill
};
panel1.Controls.Add(preview);
```

这一步只把控件放了进去。什么时候连接、用户点关闭时怎么处理，都由您的应用决定。

1. **连接。** 窗口显示后，在界面线程上调用 `await preview.PreviewControl.ConnectAndVerifyAsync()`。比如您想断开再连回原来的子会话，第一次连接成功时记下返回的 `Id`，重连时把它传给 `ConnectAndVerifyAsync`。原来的子会话已经结束的话，这次重连就会取消。具体可以看 [ChildSessionCheck](../../tools/ChildSessionCheck/Program.cs) 里的 `CheckAsync` 和 `CheckInSessionAsync`。
2. **显示。** 有时候还需要您手动输入密码，所以在等连接完成的这段时间里，就要把登录界面显示出来。我们自己的窗口用定时器调用 [RefreshSessionStatus](../SideStage.App/UI/MainWindow/ParchmentPreviewForm.cs)，读取 RDP 的连接状态和 Windows 返回的会话信息，再调用 `preview.SetPreviewState` 决定显示登录界面还是桌面。
3. **断开。** 想保留里面运行的程序，调用 `preview.PreviewControl.DisconnectPreview()` 即可。要结束子会话，另有[注销接口](../SideStage.Core/Sessions/IChildSessionTerminator.cs)。

## 其他几个文件夹呢？

1. [RemoteDesktop](./RemoteDesktop/) 管连接和画面。比如子会话是 1080p，窗口只有 960 × 640，画面要放多大、黑边占多少，看 [PreviewViewport.cs](./RemoteDesktop/PreviewViewport.cs)。要把点击的位置换算回子会话里的坐标，看面板的 `TryMapToRemotePoint`。
2. [Input](./Input/) 管子会话里的键鼠输入和快捷键。这里的 `ChildMouseRelay` 等类型沿用了 `SideStage.Windows.RemoteDesktop` 这个命名空间，原来引用过的项目可以继续用原来的 `using`。
3. [Processes](./Processes/) 管在指定子会话里启动程序和查询运行情况。需要在子会话里完成的操作，会交给 [SideStage.SessionAgent](../SideStage.SessionAgent/README.md)。
4. [Platform/Windows](./Platform/Windows/) 里有 Windows 凭据管理器和主桌面恢复相关的代码。[Interop](./Interop/) 里放的是 RDP 控件用到的原生接口声明。

（PS：只想查一下子会话有没有开的话，直接引用 [SideStage.Core](../SideStage.Core/README.md) 就够了。）

[返回源码目录](../README.md) · [画面相关测试](../../tests/SideStage.Core.Tests/RemoteDesktop/)
