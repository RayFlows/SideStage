# SideStage.Core

如果您只是想知道「这台电脑的子会话功能开了没」「上次断开的子会话还在吗」，引用 [SideStage.Core.csproj](./SideStage.Core.csproj) 就可以了。读这几个状态的时候不用打开 SideStage，也不用登录子会话。

比如您可以在自己的程序里这样查：

```csharp
using SideStage.Core.Platform.Windows;

var inspector = new WindowsSessionInspector();
Console.WriteLine($"子会话功能已开启：{inspector.IsChildSessionsEnabled()}");
var child = inspector.TryGetChildSession();
Console.WriteLine(child is null ? "当前无子会话" : $"子会话 {child.Id}，状态为 {child.ConnectionState}");
```

仓库里有个现成的[小工具](../../tools/SessionProbe/Program.cs)，还会把锁屏状态、查询失败时 Windows 返回的错误码一起打出来。

## 已经开启了子会话功能，怎么还会显示「无子会话」？

举个例子，您打开子会话功能，重启电脑，登录主桌面。这时候 `IsChildSessionsEnabled()` 可以是 `true`，`TryGetChildSession()` 也可以是 `null`。等您连接一次，Windows 给子会话分配了编号，再查就能看到它了。

之后如果您点了「断开连接」，一般还能查到原来的编号，状态变成了 `Disconnected`。如果您点的是「注销子会话」，等 Windows 注销完，再查就是 `null` 了。

（\*已经读到编号，但暂时查不到状态的情况也有。此时可以看 [SessionSnapshot](./Sessions/SessionSnapshot.cs) 里的 `StateQueryError`。）

## 具体改哪里？

1. [Sessions](./Sessions/) 里定义了能查哪些信息、返回的结果是什么。比如 `IsDesktopReady` 要同时满足会话处于活动状态、桌面已确认解锁这两个条件。
2. [Platform/Windows](./Platform/Windows/) 里是实际调用 Windows 的代码。查询看 [WindowsSessionInspector.cs](./Platform/Windows/WindowsSessionInspector.cs)，启用和注销分别看 [WindowsChildSessionConfigurator.cs](./Platform/Windows/WindowsChildSessionConfigurator.cs) 和 [WindowsChildSessionTerminator.cs](./Platform/Windows/WindowsChildSessionTerminator.cs)。
3. [Processes](./Processes/) 里定义了在子会话里打开程序时要提供哪些信息、怎么查这个程序还在不在。实际启动过程可以接着看 [SideStage.Windows](../SideStage.Windows/README.md)。

[返回源码目录](../README.md) · [会话相关测试](../../tests/SideStage.Core.Tests/Platform/Windows/)
