# 参与 SideStage 的开发

首先非常感谢您愿意花时间给 SideStage 修 bug 或者加功能啦~

如果您已经把项目拉下来了，想找某个功能具体写在哪里，可以直接看[源码目录](./src/README.md)。如果您是想在自己的应用里用到子会话，可以从[读取本机的会话信息](./src/SideStage.Core/README.md)或者[把 RDP 画面放进自己的窗口](./src/SideStage.Windows/README.md)开始看。

## 我想交一个 PR，需要做些什么？

1. **先看一下这个问题怎么复现。** 比如「快捷键用不了」，是在主桌面就用不了，还是点了一下子会话里的应用之后才用不了？这两种情况要看的代码其实在两个地方。已经有对应 issue 的话，在 PR 里附上编号即可。
2. **从 `main` 新建一个分支。** 看名字能知道您准备做什么就好。比如加观看模式可以叫 `feat/watch-mode`，修复滚轮误改分辨率可以叫 `fix/resolution-scroll`。文档和发版分别用 `docs/` 和 `release/` 开头。如果您准备加一个涉及好几个地方的功能，建议先开个 issue 说一下具体想解决什么问题，我们可以一起讨论一下怎么做。
3. **改完之后自己试一下。** 可以照着首页的[源码运行](./README.md#源码运行)跑一遍。涉及窗口、子会话或者安装更新的改动，具体怎么测可以看[这里](./tests/README.md)。
4. **向 `main` 提交 PR。** 写一下原来是什么情况、现在是什么情况，您自己测了哪些。改了界面的话麻烦带一张截图，拖动、闪烁之类的问题录个小视频会更直观。

（PS：如果您手边只有一台电脑，有些情况确实不太好测。比如从另一台电脑断开远程桌面之后，主桌面能不能接回来。这种在 PR 里面说一下就好。）

## 代码怎么写？

文件开头用中文写一下这个文件具体是做什么的。每个方法上面用 `/// <summary>` 写一下调用它会做什么，涉及参数、返回值、异常的地方可以再补充说明。方法里面有些判断光看代码很难猜到原因，麻烦顺手写一下为什么要这么做。

（PS：`///` 是 C# 里写 XML 文档注释的一种方式。比如您在 Visual Studio 里把鼠标放到调用的方法上，就能看到 `<summary>` 里写的说明。）

举个例子，连上子会话后点窗口右上角的 ×，我们会在弹出「注销并关闭」的确认框之前读一次子会话编号。您点了确认之后，怎么又要读一次？

```csharp
/*
 * 文件职责：在用户确认注销后，再核对一次弹窗时显示的子会话编号。
 * 用户在确认框上停留的这段时间里，原来的子会话可能已经结束了。
 */
using SideStage.Core.Sessions;

internal static class LogoffCheck
{
    /// <summary>检查当前的子会话编号与用户确认注销的编号是否一致。</summary>
    /// <param name="confirmed">弹窗时显示给用户的子会话编号。</param>
    /// <param name="current">用户点确认后重新查到的编号，子会话已结束时为空。</param>
    /// <returns>两次读到的编号相同时返回 true。</returns>
    internal static bool CanLogoff(SessionId confirmed, SessionId? current)
    {
        // 如果这期间又登录了一个子会话，刚刚点的确认只对原来那个有效。
        return current == confirmed;
    }
}
```

这里为了举例只比对了编号，实际关窗口时还会检查连接状态，详见 [PreviewClose.cs](./src/SideStage.App/Features/Connection/PreviewClose.cs)。

## 改完了，怎么知道有没有影响到原来的功能？

比如这次改的是「检查更新」，GitHub 上已经有了新版，CNB 还在同步。您从高级设置里点了一次「立即检查更新」，没有弹窗。那开着「启动时检查更新」再打开一次 SideStage 呢？等 CNB 同步好了，两个下载来源都能选吗？上次选的 GitHub 还记得吗？

1. [ReleaseUpdateFeedTests.cs](./tests/SideStage.App.Tests/ReleaseUpdateFeedTests.cs) 里可以分别给两个仓库填不同的版本号和附件，看看最后检查到了哪一版。这里用的是测试数据，自己跑的时候也不用发一个真的测试版。
2. [UpdateEntryTrial.cs](./tests/SideStage.App.FrameCheck/UpdateEntryTrial.cs) 会打开主窗口，分别从启动和侧栏两个入口检查。怎么单独跑这几项可以看[窗口验收](./tests/SideStage.App.FrameCheck/README.md)。
3. 假如还改了下载或安装，记得试一下下载到一半点取消，再点一次下载。安装和重启可以用[隔离升级测试](./packaging/windows/README.md)。

在 PR 里把您试过的步骤和结果写下来就好。比如「在 Windows 11 上测了自动和手动检查，CNB 还是草稿时两个入口都没有弹窗，同步后再检查可以选两个源。只测到下载完成，没点安装。」

## Q&A

1. **Q：想给高级设置加一个选项，需要单独建一个项目吗？**\
   **A：** 一般在 [SideStage.App](./src/SideStage.App/README.md) 里就能改完。加一个选项和单独加一个模块分别怎么做，见[这两个例子](./docs/architecture.md)。

2. **Q：我把新的功能写好了，目录里的 README 也要改吗？**\
   **A：** 新增了一个模块，或者把原来的功能挪了个地方，麻烦在上一级 README 里加一下链接。您在这个目录里找代码的时候需要知道什么，写下来就行。

3. **Q：需要把活动日志整个贴出来吗？**\
   **A：** 一般贴出问题前后几行就够了。发之前看一下里面有没有您的账户名、电脑名和个人文件路径，截图里也一样。密码、令牌和凭据文件请留在本机。
