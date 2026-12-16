# 这两个小工具是干什么的？

## SessionProbe

比如首页显示「本窗口未连接」，您又想知道之前的子会话还在不在，可以在仓库根目录跑一下：

```powershell
dotnet run --project tools/SessionProbe -c Release
```

[SessionProbe](./SessionProbe/Program.cs) 会把当前会话的编号、子会话功能有没有开启、当前有没有子会话，以及能读到的锁屏状态打印出来。这个工具只读本机状态。

（\*`Child session: none` 表示当前没有查到子会话。`Child sessions enabled: True` 表示子会话功能已开启。这两行可以同时出现。）

## ChildSessionCheck

[ChildSessionCheck](./ChildSessionCheck/Program.cs) 是一个单独引用子会话库的小程序。想看看怎么用自己的窗口连接子会话，或者怎么确认程序确实开在子会话里，可以直接看这里的代码。

**注意：** 下面这几种用法都会在子会话里打开一个测试窗口并截图。请在专门用来测试的环境里运行。参数里的 `SessionId` 就是上面查到的子会话编号。

1. `--run`：当前没有子会话时，实际发起一次连接。已有子会话时退出。
2. `--resume <SessionId>`：连接指定的已有子会话。上面这两种方式都会断开再连一次，检查原来打开的测试程序还在不在。
3. `--attached <SessionId>`：您已经把子会话连好了，直接在里面打开测试窗口、核对画面，保留您现有的连接。

测试结束时会清理这次启动的示例程序。画面检查用的是 `1920 × 1080`，如果您自己连进去的时候选了别的分辨率，尺寸检查就过不了。

[返回源码目录](../src/README.md) · [其他测试](../tests/README.md)
