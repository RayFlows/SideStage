# SideStage.App

我们平时打开的 SideStage 就是这个项目。想改窗口长什么样子，可以看 [UI](./UI/README.md)。想改某个按钮点了之后具体做什么，可以看 [Features](./Features/README.md)。

## 从打开 SideStage 到连进子会话，中间发生了什么？

1. [Program.cs](./Program.cs) 先读一下您有没有开「启动时请求管理员权限」，再打开主窗口。我们平时看到的这个窗口叫 [ParchmentPreviewForm](./UI/MainWindow/ParchmentPreviewForm.cs)。
2. `BuildCenterCard` 把首页的环境检查表画出来，`RefreshSessionStatus` 定期去读本机的会话情况。所以就算您没点过「连接」，这里也能看到之前开过的子会话。
3. 您点「连接」之后，`ConnectPreview` 会先看有没有保存过登录凭据。如果没保存，第一次会直接打开「登录凭据」这个页面，之后再点就会询问您要不要直接连接。（\*如果您之前选了直接连接并勾了「不再提示」，就会跳过这一步。）
4. 确认连接后，`StartPreviewConnection` 会先把侧栏收起来，再调用 [SideStage.Windows](../SideStage.Windows/README.md) 里的 RDP 控件。接下来要显示登录界面还是直接显示子会话的桌面，就看这次连接的实际情况了。

## 配置和图片放在哪里？

1. **用户的设置。** [Settings](./Settings/README.md) 里可以看到分辨率、静音、快捷键、窗口大小和更新偏好分别存在哪里。
2. **应用的素材。** 侧栏的齿轮、首页内框、字体和下载源图标在 [Artwork](./Artwork/) 里面。窗口左上角和安装包用的图标在 [assets/branding](../../assets/branding/)。换了文件名的话记得看一下[项目文件](./SideStage.App.csproj)里对应的路径。

（PS：您可能还会看到一个 [ClassicPreviewForm.cs](./UI/MainWindow/ClassicPreviewForm.cs)。这是用 `--classic` 打开的旧版窗口。两个窗口共用了一部分设置，窗口大小是分开记的。）

[返回源码目录](../README.md) · [怎么加功能](../../docs/architecture.md) · [窗口测试](../../tests/SideStage.App.FrameCheck/README.md)
