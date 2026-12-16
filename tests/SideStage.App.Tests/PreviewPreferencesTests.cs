/*
 * 文件职责：验证桌面应用跨窗口恢复画面、声音、快捷键和输入模式的情况。
 * 隔离约定：使用临时注册表键模拟不同窗口的读写顺序。
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;
using SideStage.Windows.RemoteDesktop;

using SideStage.Input;

namespace SideStage.App.Tests;

/// <summary>覆盖新安装、重新打开窗口、损坏配置与两个窗口同时修改偏好的场景。</summary>
[TestClass]
public sealed class PreviewPreferencesTests
{
    private readonly string _id = Guid.NewGuid().ToString("N");
    private string Key => $@"Software\SideStage.Tests\{_id}";

    /// <summary>清除本次用例创建的临时用户偏好。</summary>
    [TestCleanup]
    public void CleanUp() => Registry.CurrentUser.DeleteSubKey(Key, false);

    /// <summary>旧版没有游戏鼠标记录。两种模式分别保存，观看期间暂停游戏鼠标仍保留原选择。</summary>
    [TestMethod]
    public void GameMouseSurvivesWatchModeAndUpgrade()
    {
        var first = new PreviewPreferences(Key);
        Assert.IsFalse(first.GameMouse);
        Assert.IsTrue(first.SaveGameMouse(true));
        Assert.IsTrue(first.SaveWatchMode(true));
        var next = new PreviewPreferences(Key);
        Assert.IsTrue(next.WatchMode && next.GameMouse);
        Assert.IsTrue(next.SaveGameMouse(false));
        Assert.IsFalse(new PreviewPreferences(Key).GameMouse);
        Assert.IsTrue(new PreviewPreferences(Key).WatchMode);
    }

    /// <summary>读取旧版自定义尺寸，切换不同预设后保留最近一次输入的宽高，包括另一窗口刚刚提交的值。</summary>
    [TestMethod]
    public void PresetsRetainLastCustomDimensions()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("PreviewResolution", """{"Width":1728,"Height":972,"Custom":true}""");
        var original = new PreviewPreferences(Key);
        Assert.IsTrue(original.SaveDisplay(ChildSessionPreviewSettings.Default, false));
        var next = new PreviewPreferences(Key);
        Assert.IsFalse(next.CustomResolution);
        Assert.AreEqual(new RemoteDesktopResolution(1728, 972), next.LastCustomResolution);
        var changed = new RemoteDesktopResolution(1500, 900);
        Assert.IsTrue(next.SaveDisplay(new(changed), true));
        Assert.IsTrue(original.SaveDisplay(new(new(1280, 720)), false));
        var reopened = new PreviewPreferences(Key);
        Assert.AreEqual(new RemoteDesktopResolution(1280, 720), reopened.Display.Resolution);
        Assert.AreEqual(changed, reopened.LastCustomResolution);
    }

    /// <summary>历史输入损坏时仍可使用当前预设。</summary>
    [TestMethod]
    public void InvalidCustomHistoryKeepsCurrentPreset()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("PreviewResolution", """{"Width":1280,"Height":720,"Custom":false,"LastWidth":50,"LastHeight":600}""");
        var restored = new PreviewPreferences(Key);
        Assert.AreEqual(new RemoteDesktopResolution(1280, 720), restored.Display.Resolution);
        Assert.IsNull(restored.LastCustomResolution);
    }

    /// <summary>旧版只允许修改设置键。升级时先保留这项选择，避免新增的默认键占用同一个组合。</summary>
    [TestMethod]
    [DataRow(SettingsHotkey.WatchModeDefault)]
    [DataRow(SettingsHotkey.GameMouseDefault)]
    public void LegacyShortcutTakesPrecedenceOverNewDefaults(Keys legacy)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("OpenSettingsHotkey", (int)legacy);
        var upgraded = new PreviewPreferences(Key);
        Assert.AreEqual(legacy, upgraded.OpenSettingsKey);
        Assert.AreEqual(legacy == SettingsHotkey.WatchModeDefault ? Keys.None : SettingsHotkey.WatchModeDefault,
            upgraded.WatchModeKey);
        Assert.AreEqual(legacy == SettingsHotkey.GameMouseDefault ? Keys.None : SettingsHotkey.GameMouseDefault,
            upgraded.GameMouseKey);
        Assert.AreEqual(1, key.ValueCount);
    }

    /// <summary>单个值损坏时，其默认组合也要让给另一项已保存的快捷键。主动清除的键继续留空。</summary>
    [TestMethod]
    public void MissingShortcutCannotDisplaceSavedChoice()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("OpenSettingsHotkey", (int)Keys.X);
        key.SetValue("WatchModeHotkey", (int)SettingsHotkey.Default);
        key.SetValue("GameMouseHotkey", 0);
        var restored = new PreviewPreferences(Key);
        Assert.AreEqual(Keys.None, restored.OpenSettingsKey);
        Assert.AreEqual(SettingsHotkey.Default, restored.WatchModeKey);
        Assert.AreEqual(Keys.None, restored.GameMouseKey);
    }

    /// <summary>观看开关、两个提醒和两个快捷键分开保存，清除其中一项不影响另一项。</summary>
    [TestMethod]
    public void WatchPreferencesRemainIndependent()
    {
        var initial = new PreviewPreferences(Key);
        Assert.IsFalse(initial.WatchMode);
        Assert.AreEqual(Keys.Control | Keys.Alt | Keys.W, initial.WatchModeKey);
        Assert.AreEqual(Keys.Control | Keys.Alt | Keys.G, initial.GameMouseKey);
        Assert.IsTrue(initial.SaveWatchMode(true));
        Assert.IsTrue(initial.SaveWatchModeKey(Keys.None));
        Assert.IsTrue(initial.SaveGameMouseKey(Keys.F8));
        Assert.IsTrue(initial.SuppressReminder(mousePause: true));
        var saved = new PreviewPreferences(Key);
        Assert.IsTrue(saved.WatchMode);
        Assert.IsTrue(saved.HideMousePauseReminder);
        Assert.IsFalse(saved.HideWatchClickReminder);
        Assert.AreEqual(Keys.None, saved.WatchModeKey);
        Assert.AreEqual(Keys.F8, saved.GameMouseKey);
        Assert.IsTrue(saved.SuppressReminder(mousePause: false));
        Assert.IsTrue(new PreviewPreferences(Key).HideWatchClickReminder);
    }

    /// <summary>核对三种入口的跨窗口恢复，损坏的样式值只影响入口本身。</summary>
    [TestMethod]
    public void SettingsEntryRoundTrips()
    {
        var current = new PreviewPreferences(Key);
        Assert.AreEqual(SettingsEntryStyle.Brass, current.EntryStyle);
        foreach (var style in Enum.GetValues<SettingsEntryStyle>())
        {
            Assert.IsTrue(current.SaveEntryStyle(style));
            Assert.AreEqual(style, new PreviewPreferences(Key).EntryStyle);
        }
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("SettingsEntryStyle", -1);
        Assert.AreEqual(SettingsEntryStyle.Brass, new PreviewPreferences(Key).EntryStyle);
    }

    /// <summary>从新安装开始依次检查改键、取消绑定和损坏数据回退，使用独立的当前用户注册表键。</summary>
    [TestMethod]
    public void GlobalShortcutPreferenceRoundTrips()
    {
        var preferences = new PreviewPreferences(Key);
        Assert.AreEqual(SettingsHotkey.Default, preferences.OpenSettingsKey);
        Keys custom = Keys.Alt | Keys.Shift | Keys.F9;
        Assert.IsTrue(preferences.SaveOpenSettingsKey(custom));
        Assert.AreEqual(custom, new PreviewPreferences(Key).OpenSettingsKey);
        Assert.IsTrue(preferences.SaveOpenSettingsKey(Keys.None));
        Assert.AreEqual(Keys.None, new PreviewPreferences(Key).OpenSettingsKey);
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("OpenSettingsHotkey", (int)Keys.X);
        Assert.AreEqual(SettingsHotkey.Default, new PreviewPreferences(Key).OpenSettingsKey);
    }

    /// <summary>两个窗口分别改分辨率和宽高比时，后写入的一方只能更新自己动过的选项。</summary>
    [TestMethod]
    public void StaleWindowPreservesOtherWindowsResolution()
    {
        var first = new PreviewPreferences(Key);
        var stale = new PreviewPreferences(Key);
        var resolution = new RemoteDesktopResolution(1728, 972);
        Assert.IsTrue(first.SaveDisplay(new(resolution), true));
        Assert.IsTrue(stale.SaveDisplay(new(stale.Display.Resolution, preserveAspectRatio: false), false));
        var loaded = new PreviewPreferences(Key);
        Assert.AreEqual(resolution, loaded.Display.Resolution);
        Assert.IsTrue(loaded.CustomResolution);
        Assert.IsFalse(loaded.Display.PreserveAspectRatio);
    }

    /// <summary>缺失、无效或超出范围的显示记录使用默认值，已保存的声音设置仍可恢复。</summary>
    [TestMethod]
    [DataRow("broken")]
    [DataRow("{\"Width\":9000,\"Height\":600,\"Custom\":true}")]
    public void DamagedDisplayDoesNotResetAudio(string invalid)
    {
        var initial = new PreviewPreferences(Key);
        Assert.AreEqual(ChildSessionPreviewSettings.Default, initial.Display);
        Assert.AreEqual(ChildSessionAudioMode.DoNotPlay, initial.Audio);
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("PreviewResolution", invalid);
        key.SetValue("PreviewScaling", 77);
        key.SetValue("PreviewMuted", 0);
        var loaded = new PreviewPreferences(Key);
        Assert.AreEqual(ChildSessionPreviewSettings.Default, loaded.Display);
        Assert.AreEqual(ChildSessionAudioMode.RedirectToThisComputer, loaded.Audio);
    }
}
