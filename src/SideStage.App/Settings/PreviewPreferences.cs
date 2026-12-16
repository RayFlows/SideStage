/*
 * 文件职责：为当前 Windows 用户记住画面、声音、输入模式、快捷键和设置入口样式。
 * 保存时机：用户的修改被预览控件接受后立即写入。每个窗口只写自己改过的选项，
 * 避免另一个窗口使用较早的设置覆盖新选择。自定义模式和宽高作为一个值保存。
 */
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using SideStage.Windows.RemoteDesktop;

using SideStage.Input;

namespace SideStage.App;

/// <summary>保存在用户配置里的入口样式。贴顶时的临时图标只由窗口决定。</summary>
internal enum SettingsEntryStyle { Brass = 0, Paperclip = 1, Standard = 2 }

/// <summary>窗口创建时读取一次用户偏好。预览控件仍然只接收普通参数，可由其他宿主独立使用。</summary>
internal sealed class PreviewPreferences
{
    private readonly string _keyPath;
    private sealed record SavedResolution(int Width, int Height, bool Custom, int? LastWidth = null, int? LastHeight = null);

    internal ChildSessionPreviewSettings Display { get; private set; } = ChildSessionPreviewSettings.Default;
    internal bool CustomResolution { get; private set; }
    internal RemoteDesktopResolution? LastCustomResolution { get; private set; }
    internal ChildSessionAudioMode Audio { get; private set; } = ChildSessionAudioMode.DoNotPlay;
    internal Keys OpenSettingsKey { get; private set; } = SettingsHotkey.Default;
    internal Keys WatchModeKey { get; private set; } = SettingsHotkey.WatchModeDefault;
    internal Keys GameMouseKey { get; private set; } = SettingsHotkey.GameMouseDefault;
    internal bool WatchMode { get; private set; }
    internal bool GameMouse { get; private set; }
    internal bool HideWatchClickReminder { get; private set; }
    internal bool HideMousePauseReminder { get; private set; }
    internal SettingsEntryStyle EntryStyle { get; private set; } = SettingsEntryStyle.Brass;

    /// <summary>从当前用户的应用设置恢复已知值。旧版本没有记录的项目，以及损坏的单项，使用原默认值。</summary>
    internal PreviewPreferences(string keyPath)
    {
        _keyPath = keyPath;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            if (key is null) return;
            var resolution = Display.Resolution;
            if (ReadResolution(key) is { } saved)
            {
                resolution = new(saved.Width, saved.Height);
                CustomResolution = saved.Custom;
                LastCustomResolution = ReadCustomSize(saved);
            }
            var scaling = key.GetValue("PreviewScaling") is int mode && Enum.IsDefined((PreviewScalingMode)mode)
                ? (PreviewScalingMode)mode : Display.ScalingMode;
            Display = new(resolution, scaling, key.GetValue("PreviewKeepAspect") is not 0);
            if (key.GetValue("PreviewMuted") is 0) Audio = ChildSessionAudioMode.RedirectToThisComputer;
            if (key.GetValue("SettingsEntryStyle") is int style && Enum.IsDefined((SettingsEntryStyle)style))
                EntryStyle = (SettingsEntryStyle)style;
            RestoreShortcuts(key);
            WatchMode = key.GetValue("WatchMode") is 1;
            GameMouse = key.GetValue("GameMouse") is 1;
            HideWatchClickReminder = key.GetValue("HideWatchClickReminder") is 1;
            HideMousePauseReminder = key.GetValue("HideMousePauseReminder") is 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // 用户配置暂时不可读时仍允许正常打开预览窗口。
        }
    }

    /// <summary>兼容只有宽、高和模式的旧记录。分辨率记录损坏时继续恢复声音和缩放。</summary>
    private static SavedResolution? ReadResolution(RegistryKey key)
    {
        if (key.GetValue("PreviewResolution") is not string json) return null;
        try
        {
            var saved = JsonSerializer.Deserialize<SavedResolution>(json);
            return saved is { Width: >= 200 and <= 8192, Height: >= 200 and <= 8192 } ? saved : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>自定义模式直接沿用当前尺寸。预设模式单独校验上一次填写的尺寸。</summary>
    private static RemoteDesktopResolution? ReadCustomSize(SavedResolution? saved) => saved switch
    {
        { Custom: true } => new(saved.Width, saved.Height),
        { LastWidth: >= 200 and <= 8192, LastHeight: >= 200 and <= 8192 } =>
            new(saved.LastWidth.Value, saved.LastHeight.Value),
        _ => null
    };

    /// <summary>先保留用户选定的组合，再补齐缺失项。旧版设置键可能已占用新版观看或游戏鼠标的默认组合。</summary>
    private void RestoreShortcuts(RegistryKey key)
    {
        HashSet<Keys> assigned = [];
        var settings = ReadChord(key, "OpenSettingsHotkey", assigned);
        var watch = ReadChord(key, "WatchModeHotkey", assigned);
        var mouse = ReadChord(key, "GameMouseHotkey", assigned);
        OpenSettingsKey = settings ?? (assigned.Contains(OpenSettingsKey) ? Keys.None : OpenSettingsKey);
        WatchModeKey = watch ?? (assigned.Contains(WatchModeKey) ? Keys.None : WatchModeKey);
        GameMouseKey = mouse ?? (assigned.Contains(GameMouseKey) ? Keys.None : GameMouseKey);
    }

    /// <summary>缺失或损坏的记录允许回退到默认值。主动清除的键和重复组合留空，读取时不改写用户配置。</summary>
    private static Keys? ReadChord(RegistryKey key, string name, HashSet<Keys> assigned)
    {
        if (key.GetValue(name) is not int value) return null;
        if (value == 0) return Keys.None;
        var chord = (Keys)value;
        if (!SettingsHotkey.IsAllowed(chord)) return null;
        return assigned.Add(chord) ? chord : Keys.None;
    }

    /// <summary>保存已确认的观看模式，登录期间保持正常输入。</summary>
    internal bool SaveWatchMode(bool enabled)
    {
        WatchMode = enabled;
        return TryWrite(key => key.SetValue("WatchMode", enabled ? 1 : 0));
    }

    /// <summary>保存用户选择的游戏鼠标开关。观看模式、失焦和代理停止只影响当次输入。</summary>
    internal bool SaveGameMouse(bool enabled)
    {
        GameMouse = enabled;
        return TryWrite(key => key.SetValue("GameMouse", enabled ? 1 : 0));
    }

    /// <summary>按弹窗来源分别记住不再提示的选择。</summary>
    internal bool SuppressReminder(bool mousePause)
    {
        if (mousePause) HideMousePauseReminder = true;
        else HideWatchClickReminder = true;
        return TryWrite(key => key.SetValue(mousePause ? "HideMousePauseReminder" : "HideWatchClickReminder", 1));
    }

    /// <summary>保存本机已接受的观看模式快捷键。</summary>
    internal bool SaveWatchModeKey(Keys keys)
    {
        WatchModeKey = keys;
        return TryWrite(key => key.SetValue("WatchModeHotkey", (int)keys));
    }

    /// <summary>保存本机已接受的游戏鼠标快捷键。</summary>
    internal bool SaveGameMouseKey(Keys keys)
    {
        GameMouseKey = keys;
        return TryWrite(key => key.SetValue("GameMouseHotkey", (int)keys));
    }

    /// <summary>保存本窗口实际变动的画面选项。自定义宽高即使恰好等于预设，也会恢复为可编辑模式。</summary>
    internal bool SaveDisplay(ChildSessionPreviewSettings settings, bool custom)
    {
        if (Display == settings && CustomResolution == custom) return true;
        var lastCustom = LastCustomResolution;
        if (!TryWrite(key =>
        {
            if (Display.Resolution != settings.Resolution || CustomResolution != custom)
            {
                // 切换预设时取最近一次保存的自定义尺寸，兼顾同时打开的其他窗口。
                lastCustom = custom ? settings.Resolution : ReadCustomSize(ReadResolution(key)) ?? lastCustom;
                key.SetValue("PreviewResolution", JsonSerializer.Serialize(new SavedResolution(
                    settings.Resolution.Width, settings.Resolution.Height, custom, lastCustom?.Width, lastCustom?.Height)));
            }
            if (Display.ScalingMode != settings.ScalingMode)
                key.SetValue("PreviewScaling", (int)settings.ScalingMode);
            if (Display.PreserveAspectRatio != settings.PreserveAspectRatio)
                key.SetValue("PreviewKeepAspect", settings.PreserveAspectRatio ? 1 : 0);
        })) return false;
        Display = settings;
        CustomResolution = custom;
        LastCustomResolution = lastCustom;
        return true;
    }

    /// <summary>保存已接受的静音选择，供下次创建预览时使用。</summary>
    internal bool SaveAudio(ChildSessionAudioMode audio)
    {
        if (Audio == audio) return true;
        if (!TryWrite(key => key.SetValue("PreviewMuted", audio == ChildSessionAudioMode.DoNotPlay ? 1 : 0)))
            return false;
        Audio = audio;
        return true;
    }

    /// <summary>只写入用户在设置页点选的样式。保存失败时仍沿用本次选择。</summary>
    internal bool SaveEntryStyle(SettingsEntryStyle style)
    {
        EntryStyle = style;
        return TryWrite(key => key.SetValue("SettingsEntryStyle", (int)style));
    }

    /// <summary>记录已被系统接受的设置快捷键。保存失败时仍保留本次启动的选择。</summary>
    internal bool SaveOpenSettingsKey(Keys keys)
    {
        OpenSettingsKey = keys;
        return TryWrite(key => key.SetValue("OpenSettingsHotkey", (int)keys));
    }

    /// <summary>写入当前账户的注册表。失败时让调用方提示用户，仍保留本次已经生效的设置。</summary>
    private bool TryWrite(Action<RegistryKey> write)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(_keyPath);
            write(key);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
