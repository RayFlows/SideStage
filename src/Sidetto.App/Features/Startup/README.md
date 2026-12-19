# 子会话启动项

举个例子，您希望某个软件在开机登录主桌面的时候正常启动，但是登录子会话的时候又不希望它再开一遍。我们在「高级设置 → 子会话启动项」里关掉的就是后面这一次。

## 具体是怎么关的？

1. **先看这个应用是怎么启动的。** [StartupRegistrations.cs](./StartupRegistrations.cs) 读取注册表里的启动命令和启动文件夹里的快捷方式，[StartupInventory.ps1](./StartupInventory.ps1) 查登录时触发的计划任务和应用包里声明的启动项。[StartupInventory.cs](./StartupInventory.cs) 把两边的结果合起来存到本机，下次打开页面可以直接显示。点扫描会重新查一遍。
2. **您关掉某个启动项之后，原来的启动方式怎么处理？** `StartupRegistrations` 会重新读一次这条启动项。如果应用自己改过启动命令，Sidetto 会提示重新扫描。确认还是原来那一条后，才会备份原来的内容，把启动入口换成 `Sidetto.StartupGate.exe`。
3. **下次登录时，Windows 会先运行这个小程序。** [Dispatcher.cs](./StartupGate/Dispatcher.cs) 会向主桌面上的 [StartupSessionBroker.cs](./StartupSessionBroker.cs) 查询这次启动发生在哪个会话。确认在当前子会话里就跳过，主桌面照常运行原来的命令。查不到结果时也会照常运行。
4. **重新打开开关或者卸载 Sidetto 时，把之前的启动方式还原。** 单独还原一项看 `SetAllowed`，卸载时一起还原看 `RestoreAll`。计划任务的原动作怎么恢复可以看 [StartupTaskRules.cs](./StartupTaskRules.cs)。

## 之前在 SideStage 里关掉的启动项呢？

举个例子，您在旧版里关掉了某个应用的子会话启动项。升级后，[StartupRegistrations.Migration.cs](./StartupRegistrations.Migration.cs) 会先找出您原来的启动命令，核对备份，再把登录入口从 `SideStage.StartupGate.exe` 换到 `Sidetto.StartupGate.exe`。这个开关还是关着的。需要管理员权限的计划任务，等您以管理员身份打开 Sidetto 时再处理。

假如这个应用更新时自己改了启动命令，就保留它新写的命令。遇到备份缺失、同名备份内容不同的情况，会保留原来的登记，等下次启动时再试。安装完一次都没打开就卸载，卸载程序也会检查旧版的入口。

## Q&A

1. **Q：我在任务管理器里关掉的启动项，Sidetto 扫出来是什么状态？**\
   **A：** 看 `StartupEntry.WindowsEnabled`。`false` 表示 Windows 里已经禁用，`null` 表示这次没能读到状态。您在 Sidetto 里单独关掉的那一项看 `Blocked`，关闭之后这个值是 `true`。

2. **Q：都已经用管理员权限打开了，怎么还有只读的？**\
   **A：** 比如有的计划任务设置了 `StopExisting`，再次触发的时候 Windows 会先结束原来的任务，再去执行新动作。等我们的启动入口开始运行，前面那一步已经做完了。所以这种任务现在只显示状态。其他情况可以看 `ReadOnlyReason`。

3. **Q：为什么普通权限打开之后，之前关掉的应用又启动了？**\
   **A：** [Program.cs](../../Program.cs) 里只有管理员窗口会启动上面提到的 `StartupSessionBroker`。如果当时没有管理员窗口在做判断，启动入口就会照原来的方式打开应用，之前保存的规则还在。

4. **Q：关掉了应用的启动项，为什么登录子会话时它还是会打开？**\
   **A：** 一个应用可能有多个启动入口。比如个人启动文件夹里有个快捷方式指向 `Startup.cmd`，脚本会依次打开两个应用。要跳过这次启动，需要关掉列表里对应的快捷方式。Sidetto 支持指向本机 `.cmd` 和 `.bat` 文件的个人快捷方式，关闭后会跳过整段脚本。主桌面仍按原快捷方式运行。

5. **Q：我只是想改「全部打开」「全部关闭」的处理呢？**\
   **A：** 批量操作看 [StartupRuleBatch.cs](./StartupRuleBatch.cs)，侧栏里的按钮、列表和扫描进度看 [ParchmentPreviewForm.StartupInventory.cs](../../UI/MainWindow/ParchmentPreviewForm.StartupInventory.cs)。

[返回功能目录](../README.md) · [扫描测试](../../../../tests/Sidetto.App.Tests/StartupInventoryTests.cs) · [开关和恢复测试](../../../../tests/Sidetto.App.Tests/StartupRuleTests.cs)
