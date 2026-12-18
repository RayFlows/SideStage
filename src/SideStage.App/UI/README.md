# 我想改一下界面，具体改哪里？

1. **改首页的环境检查表。** [ParchmentPreviewForm.cs](./MainWindow/ParchmentPreviewForm.cs) 里的 `BuildCenterCard` 决定显示哪几行，[HomeLayout.cs](./MainWindow/ParchmentPreviewForm.HomeLayout.cs) 负责根据字号和窗口大小排版。系统版本、权限这些信息怎么读、旁边打勾还是显示提示，可以看 [Environment.cs](./MainWindow/ParchmentPreviewForm.Environment.cs)。
2. **改高级设置。** 侧栏里各个分组的顺序看 `BuildSettingsDrawer`，「画面与声音」里面的选项看 `BuildCompactSettingsPanel`。这两个方法都在 [ParchmentPreviewForm.cs](./MainWindow/ParchmentPreviewForm.cs)。
3. **改开关、下拉框或者提示气泡。** [Controls](./Controls/) 里有现成的[设置行和开关](./Controls/SettingsList.cs)、[下拉框和说明文字](./Controls/PaperSettingsFields.cs)、[带圈的 i 和权限提示](./Controls/PaperInfoButton.cs)。比如想把几个权限提示的样式一起改掉，在 `PaperInfoButton` 里改一次就行。
4. **改弹窗。** 通用的确认框和提示框在 [PaperDialog.cs](./Dialogs/PaperDialog.cs)。登录提醒和更新窗口有各自的内容，分别在 [Credentials](../Features/Credentials/) 和 [Updates](../Features/Updates/README.md)。
5. **改字体和窗口外面那圈铜框。** [Theme](./Theme/) 里有[字体](./Theme/TheatreTypography.cs)、[边框](./Theme/BronzeWindowFrame.cs)和[四个圆角](./Theme/BronzeCornerEdges.cs)。拖动时才出现的问题，可以接着看 [Frame.cs](./MainWindow/ParchmentPreviewForm.Frame.cs) 和 [BorderDrag.cs](./MainWindow/ParchmentPreviewForm.BorderDrag.cs)。

## 滚动条在哪里改？

活动日志、长公告和较长的错误信息都用 [PaperTextFrame](./Controls/PaperTextFrame.cs) 和 [PaperTextView](./Controls/PaperTextView.cs)，用户可以直接选中、复制正文。设置页和更新说明里还有按钮和其他控件，这类页面用 [PaperScrollPage](./Controls/PaperScrollPage.cs)。两者共用这个文件里的 `PaperScrollThumb`，滑块的宽度、颜色和圆角在这里改一次就行。

## 怎么这么多文件都叫 ParchmentPreviewForm？

举个例子，您打开 [ParchmentPreviewForm.Hotkey.cs](./MainWindow/ParchmentPreviewForm.Hotkey.cs)，会发现里面写的是 `partial class ParchmentPreviewForm`，打开 [ParchmentPreviewForm.cs](./MainWindow/ParchmentPreviewForm.cs) 也是一样的。

这里的 `partial` 就是把同一个类分到几个文件里写。编译完之后还是同一个窗口，所以在前一个文件里写的 `AddSettingsHotkey`，后一个文件里的 `BuildSettingsDrawer` 可以直接调用。

我们把这些文件都放在 [MainWindow](./MainWindow/) 里面了。比如您在 Sidetto 栏目里点了「远程连接与主桌面」，[RemoteSettings.cs](./MainWindow/ParchmentPreviewForm.RemoteSettings.cs) 会按顺序放上 [Windows 远程桌面](./MainWindow/ParchmentPreviewForm.Recovery.cs)、[UU 远程](./MainWindow/ParchmentPreviewForm.RemoteControl.cs)和 [ToDesk](./MainWindow/ParchmentPreviewForm.ToDesk.cs) 的开关，再显示向日葵的连接说明。每一项的用法可以看[这里](../../../docs/remote-desktop.md)。

分组标题左边的[图标](./Controls/RemoteAppIcon.cs)取自本机安装的应用。读不到时，Windows 远程桌面显示一台显示器，其他三款应用显示一部手机。启动窗口时就会读取两组开关的设置，您可以直接点连接。

（PS：改排版的话建议把窗口缩到最小再看一下，尤其是开着侧栏、Windows 字号调大之后。之前就遇到过首页显示正常，右边的设置已经挤成省略号的情况。）

[返回桌面应用](../README.md) · [怎么跑窗口测试](../../../tests/SideStage.App.FrameCheck/README.md)
