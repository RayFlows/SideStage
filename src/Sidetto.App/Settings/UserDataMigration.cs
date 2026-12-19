/*
 * 文件职责：在主窗口首次读取偏好前接续旧版设置、启动项清单、日志和更新缓存。
 * 恢复约定：只处理应用认识的条目。新位置已有数据时优先使用它，保留不同的旧数据。
 */
using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace Sidetto.App;

internal static class UserDataMigration
{
    internal static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Root => Path.Combine(Local, "Sidetto");

    private static readonly string[] Settings =
    [
        "WindowSize", "ClassicWindowSize", "RequestAdministratorOnStartup", "CredentialConnectionGuide",
        "PreviewResolution", "PreviewScaling", "PreviewKeepAspect", "PreviewMuted", "SettingsEntryStyle",
        "OpenSettingsHotkey", "WatchModeHotkey", "GameMouseHotkey", "WatchMode", "GameMouse",
        "HideWatchClickReminder", "HideMousePauseReminder", "RecoverDisconnectedParentToConsole",
        "CheckUpdatesOnStartup", "ReceivePrereleaseUpdates", "SkippedUpdate", "UpdateDownloadSource",
        "AcknowledgedProjectNotice", "UuMainDesktop", "ToDeskMainDesktop", "HideUuReminder",
        "ChildAssistantEnabled", "ChildAssistantAllowRestore"
    ];

    /// <summary>同时打开两个窗口时，第二个窗口等到前一个窗口完成合并后再加载偏好。</summary>
    internal static void Run(string sid, Action<string> warn)
    {
        try
        {
            StartupUserAccess.AsUser(() =>
            {
                using var mutex = new Mutex(false, @"Global\Sidetto.UserData." + sid);
                try { if (!mutex.WaitOne(3000)) throw new IOException(); }
                catch (AbandonedMutexException) { }
                try
                {
                    try { MigrateSettings(StartupElevation.LegacySettingsKey, StartupElevation.SettingsKey); }
                    catch (Exception ex) when (ActivityLogStore.IsFileError(ex))
                    { warn("部分旧版设置未能迁移，下次启动时会重试。"); }
                    MigrateFiles(Local, warn);
                }
                finally { mutex.ReleaseMutex(); }
                return true;
            });
        }
        catch (Exception ex) when (ActivityLogStore.IsFileError(ex))
        { warn("暂时无法迁移旧版数据，下次启动时会重试。"); }
    }

    /// <summary>逐项核对类型和值。上次在写入后中断时，这次只需核对并清理已经写好的那一项。</summary>
    internal static void MigrateSettings(string previous, string current)
    {
        using var old = Registry.CurrentUser.OpenSubKey(previous);
        if (old == null) return;
        using var next = Registry.CurrentUser.CreateSubKey(current);
        CopySettings(old, next);
        // 旧键可能只读。先完成所有复制，再单独请求清理权限。
        using var cleanup = Registry.CurrentUser.OpenSubKey(previous, writable: true);
        if (cleanup == null) return;
        const RegistryValueOptions raw = RegistryValueOptions.DoNotExpandEnvironmentNames;
        foreach (var name in Settings)
        {
            var value = cleanup.GetValue(name, null, raw);
            if (value is not (string or int or long)) continue;
            if (Equals(value, next.GetValue(name, null, raw)) && next.GetValueKind(name) == cleanup.GetValueKind(name))
                cleanup.DeleteValue(name, throwOnMissingValue: false);
        }
        if (cleanup.ValueCount == 0 && cleanup.SubKeyCount == 0) Registry.CurrentUser.DeleteSubKey(previous, false);
    }

    internal static void CopySettings(RegistryKey old, RegistryKey next)
    {
        const RegistryValueOptions raw = RegistryValueOptions.DoNotExpandEnvironmentNames;
        foreach (var name in Settings)
        {
            if (next.GetValue(name, null, raw) != null) continue;
            var value = old.GetValue(name, null, raw);
            if (value is string or int or long) next.SetValue(name, value, old.GetValueKind(name));
        }
    }

    /// <summary>同一用户目录内按文件移动，跳过链接、冲突和仍被旧窗口使用的文件。</summary>
    internal static void MigrateFiles(string local, Action<string> warn)
    {
        var root = new DirectoryInfo(Path.Combine(local, "Sidetto"));
        var previous = new DirectoryInfo(Path.Combine(local, "SideStage"));
        var original = new DirectoryInfo(Path.Combine(local, "WinChildDesk"));
        if (IsLink(root)) return;
        if (!IsLink(previous))
        {
            MoveFiles(previous, "StartupInventory", name => name is "preferences.json" or "inventory.json");
            var updates = new DirectoryInfo(Path.Combine(previous.FullName, "Updates"));
            if (updates.Exists && !IsLink(updates) && !IsLink(new DirectoryInfo(Path.Combine(root.FullName, "Updates"))))
            {
                foreach (var folder in updates.EnumerateDirectories())
                    if (Regex.IsMatch(folder.Name, @"\A[0-9a-f]{64}\z") && !IsLink(folder) && !UpdateInUse(folder))
                        MoveFiles(previous, Path.Combine("Updates", folder.Name), name =>
                            name is "install.log" or "restart-error.log" or "SideStage.Updater.exe" ||
                            Regex.IsMatch(name, @"\A(?:SideStage|Sidetto)-\d+\.\d+\.\d+(?:-(?:alpha|beta|rc)\.\d+)?-Setup-x64\.exe\z"));
                RemoveEmpty(updates.FullName);
            }
            RemoveEmpty(previous.FullName);
        }
        if (!IsLink(original))
        {
            MoveFiles(original, "Logs", ActivityLogStore.OwnedName.IsMatch);
            RemoveEmpty(original.FullName);
        }

        void MoveFiles(DirectoryInfo parent, string relative, Func<string, bool> owned)
        {
            var source = new DirectoryInfo(Path.Combine(parent.FullName, relative));
            var destination = new DirectoryInfo(Path.Combine(root.FullName, relative));
            if (!source.Exists || IsLink(source) || IsLink(destination)) return;
            foreach (var file in source.EnumerateFiles())
            {
                if (!owned(file.Name) || IsLink(file)) continue;
                string path = Path.Combine(destination.FullName, file.Name);
                if (File.Exists(path)) continue;
                try
                {
                    destination.Create();
                    file.MoveTo(path);
                }
                catch (Exception ex) when (ActivityLogStore.IsFileError(ex))
                { warn("部分旧版文件正在使用或无法移动，下次启动时会重试。"); }
            }
            RemoveEmpty(source.FullName);
        }
    }

    /// <summary>旧更新器从包目录运行。在它退出前保留整份安装包和日志，下一次启动再整理。</summary>
    private static bool UpdateInUse(DirectoryInfo folder)
    {
        var worker = new FileInfo(Path.Combine(folder.FullName, "SideStage.Updater.exe"));
        if (!worker.Exists) return false;
        if (IsLink(worker)) return true;
        try
        {
            using var lease = worker.Open(FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ActivityLogStore.IsFileError(ex)) { return true; }
    }

    internal static bool IsLink(FileSystemInfo entry) => entry.LinkTarget != null ||
        (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));

    /// <summary>仅清理空目录。并发写入、未识别文件和旧版仍在使用的目录都保留。</summary>
    internal static void RemoveEmpty(string path)
    {
        try
        {
            var folder = new DirectoryInfo(path);
            if (folder.Exists && !IsLink(folder) && !folder.EnumerateFileSystemInfos().Any()) folder.Delete();
        }
        catch (Exception ex) when (ActivityLogStore.IsFileError(ex)) { }
    }
}
