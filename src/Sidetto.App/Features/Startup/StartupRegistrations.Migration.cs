/*
 * 文件职责：让已托管的个人启动项从 SideStage 的独立登录入口切换到 Sidetto。
 * 写入顺序：核对原登记和备份，准备新入口，替换并回读登记，最后才退役旧备份。
 */
using Microsoft.Win32;

namespace Sidetto.App;

internal sealed partial class StartupRegistrations
{
    internal const string GateName = "Sidetto.StartupGate.exe";
    internal const string LegacyGateName = "SideStage.StartupGate.exe";

    /// <summary>普通窗口只迁移个人登记。受保护目录等下次以管理员身份启动时再处理。</summary>
    internal List<string> MigrateLegacy()
    {
        var failures = new List<string>();
        if (LegacyDirectory != null && Directory.Exists(LegacyDirectory))
        {
            StartupUserAccess.AsUser(() =>
            {
                VisitDirectory(LegacyDirectory, false, failures, legacy: true, migrate: true);
                if (SupportsProtectedTasks) UserDataMigration.RemoveEmpty(Path.Combine(UserDataMigration.Local, "SideStage"));
                return 0;
            });
        }
        if (SupportsProtectedTasks && StartupElevation.IsAdministrator() && Directory.Exists(ProtectedStartupStore.LegacyLocation))
            VisitDirectory(ProtectedStartupStore.LegacyLocation, true, failures, legacy: true, migrate: true);
        return failures;
    }

    /// <summary>两个目录都已由调用方加锁，切换后由同一次检查统一处理旧备份。</summary>
    private void MigrateEntry(StartupEntry item)
    {
        if (!item.LegacyGate || !item.Blocked || item.Fingerprint == null) throw Stale();
        string directory = item.RequiresAdmin ? ProtectedStartupStore.Location : _gateDirectory;
        if (item.Source == "Task")
        {
            using var tasks = new StartupTaskRules(directory, item.RequiresAdmin, item.RequiresAdmin ? null : LegacyDirectory);
            tasks.Change(item, true, () =>
            {
                if (item.RequiresAdmin) ProtectedStartupStore.Validate(true);
                return PrepareGate(directory);
            }, migrate: true);
        }
        else if (item.Source == "CurrentUser") MigrateRun(item);
        else if (item.Source == "Startup") MigrateShortcut(item);
        else throw Stale();
    }

    private void MigrateRun(StartupEntry item)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var run = root.OpenSubKey(_versionKey + @"\Run", true) ?? throw Stale();
        StartupEntry? Read() => ReadRun(root, run, RegistryHive.CurrentUser, RegistryView.Registry64, "Run", item.Name);
        Verify(item, Read(), true);
        string raw = run.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? throw Stale();
        string id = GateId(raw, out bool legacy) ?? throw Stale();
        if (!legacy || BackupCommand(id, out var kind, true) == null) throw Stale();
        string extension = kind == RegistryValueKind.ExpandString ? ".expand" : ".run";
        string next = $"\"{Gate}\" {id}";
        if (next.Length > 260) throw Stale();
        PrepareGate(_gateDirectory);
        CopyBackup(Stem(id, true) + extension, Stem(id) + extension);
        Verify(item, Read(), true);
        run.SetValue(item.Name, next, RegistryValueKind.String);
        if (run.GetValue(item.Name) as string != next || Read() is not { Blocked: true, LegacyGate: false }) throw Stale();
    }

    private void MigrateShortcut(StartupEntry item)
    {
        string path = Path.Combine(_personalFolder, item.Name);
        Verify(item, ReadFolder("Startup", path), true);
        string id = Guid.ParseExact(ReadLink(path).Arguments, "N").ToString("N");
        PrepareGate(_gateDirectory);
        CopyBackup(Stem(id, true) + ".lnk", Stem(id) + ".lnk");
        string staged = Path.Combine(_gateDirectory, Guid.NewGuid().ToString("N") + ".stage.lnk");
        try
        {
            CreateLink(staged, Gate, id);
            Verify(item, ReadFolder("Startup", path), true);
            File.Replace(staged, path, null);
            if (ReadLink(path) != (Gate, id) || ReadFolder("Startup", path) is not { Blocked: true, LegacyGate: false })
                throw Stale();
        }
        finally { Retire(staged); }
    }

    private static void CheckDirectory(string directory)
    {
        var folder = new DirectoryInfo(directory);
        if (UserDataMigration.IsLink(folder) || folder.Parent != null && UserDataMigration.IsLink(folder.Parent))
            throw new IOException("启动项备份目录是文件系统链接。");
    }

    /// <summary>同一编号只能有一种原始动作。重试时可以复用完全一致的备份。</summary>
    private static void CheckBackupPaths(string previous, string current)
    {
        foreach (string path in new[] { previous, current })
        {
            if (UserDataMigration.IsLink(new FileInfo(path)) ||
                new[] { ".lnk", ".task", ".run", ".expand" }.Any(ext => ext != Path.GetExtension(path) && File.Exists(Path.ChangeExtension(path, ext))))
                throw new IOException("启动项备份存在冲突，已保留原登记。");
        }
    }

    internal static void CopyBackup(string previous, string current)
    {
        CheckBackupPaths(previous, current);
        byte[] contents = File.ReadAllBytes(previous);
        if (!File.Exists(current))
        {
            string temp = current + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { WriteNew(temp, contents); File.Move(temp, current); }
            finally { Retire(temp); }
        }
        if (!contents.AsSpan().SequenceEqual(File.ReadAllBytes(current)))
            throw new IOException("新旧启动项备份内容不同，已保留原登记。");
    }

    /// <summary>断电可能发生在入口切换和删除旧备份之间。仅清理由当前登记确认并逐字节比对过的副本。</summary>
    private static void RetireDuplicates(string previous, string current, HashSet<string> confirmed)
    {
        if (confirmed.Count == 0) return;
        CheckDirectory(current);
        foreach (string file in confirmed)
        {
            string old = Path.Combine(previous, file), next = Path.Combine(current, file);
            if (!File.Exists(old) || !File.Exists(next)) continue;
            CheckBackupPaths(old, next);
            if (File.ReadAllBytes(old).AsSpan().SequenceEqual(File.ReadAllBytes(next))) Retire(old);
        }
    }
}
