/*
 * 文件职责：模拟新装、跨版本更新、中断重试和同时存在两套配置的情况。
 * 每个用例只使用自己的注册表子树和临时目录。
 */
using Microsoft.Win32;
using Sidetto.App;

namespace Sidetto.App.Tests;

[TestClass]
public sealed class UserDataMigrationTests
{
    private readonly string _key = @"Software\Sidetto.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _local = Directory.CreateTempSubdirectory("Sidetto.Upgrade.").FullName;
    private string Old => _key + @"\SideStage";
    private string New => _key + @"\Sidetto";

    [TestCleanup]
    public void Clean()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, false);
        Directory.Delete(_local, true);
    }

    [TestMethod]
    public void CleanInstallCreatesNoUserData()
    {
        UserDataMigration.MigrateSettings(Old, New);
        UserDataMigration.MigrateFiles(_local, warning => Assert.Fail(warning));
        using var key = Registry.CurrentUser.OpenSubKey(_key);
        Assert.IsNull(key);
        Assert.IsEmpty(Directory.GetFileSystemEntries(_local));
    }

    /// <summary>保留用户明确关闭的开关，核对字符串、DWORD 和公告的 QWORD。</summary>
    [TestMethod]
    public void SettingsSurviveUpgradeAndSecondLaunch()
    {
        var oldUpdates = new UpdatePreferences(Old);
        oldUpdates.SetStartup(false);
        oldUpdates.SetPrereleases(true);
        oldUpdates.Skip("0.3.0-beta.5");
        oldUpdates.SetDownloadSource(false);
        oldUpdates.AcknowledgeNotice(638710000000000000L);
        StartupElevation.SetEnabled(Old, false);
        AssistantPreferences.WriteAllowRestore(Old, false);
        AssistantPreferences.WriteEnabled(Old, false);
        using (var key = Registry.CurrentUser.CreateSubKey(Old))
        {
            foreach (string name in new[] { "WindowSize", "ClassicWindowSize", "PreviewResolution" })
                key.SetValue(name, """{"Width":1728,"Height":972}""");
            foreach (string name in new[] { "CredentialConnectionGuide", "PreviewScaling", "PreviewKeepAspect",
                "PreviewMuted", "SettingsEntryStyle", "OpenSettingsHotkey", "WatchModeHotkey", "GameMouseHotkey",
                "WatchMode", "GameMouse", "HideWatchClickReminder", "HideMousePauseReminder",
                "RecoverDisconnectedParentToConsole", "UuMainDesktop", "ToDeskMainDesktop", "HideUuReminder" })
                key.SetValue(name, 1);
        }
        UserDataMigration.MigrateSettings(Old, New);
        UserDataMigration.MigrateSettings(Old, New);
        using var previous = Registry.CurrentUser.OpenSubKey(Old);
        Assert.IsNull(previous);
        using var current = Registry.CurrentUser.OpenSubKey(New)!;
        Assert.AreEqual(27, current.ValueCount);
        Assert.AreEqual("""{"Width":1728,"Height":972}""", current.GetValue("WindowSize"));
        Assert.AreEqual(1, current.GetValue("WatchModeHotkey"));
        Assert.IsFalse(StartupElevation.IsEnabled(New));
        Assert.AreEqual(new AssistantPreferences(false, false), AssistantPreferences.Read(New));
        var updates = new UpdatePreferences(New);
        Assert.IsFalse(updates.CheckOnStartup());
        Assert.IsTrue(updates.ReceivePrereleases(null));
        Assert.IsTrue(updates.IsSkipped("0.3.0-beta.5"));
        Assert.IsFalse(updates.PreferDomesticSource());
        Assert.IsTrue(updates.HasReadNotice(638710000000000000L));
    }

    [TestMethod]
    public void ResumesAfterWriteWithoutOverwritingNewerOrUnknownValues()
    {
        using var previous = Registry.CurrentUser.CreateSubKey(Old);
        using var current = Registry.CurrentUser.CreateSubKey(New);
        using var nested = previous.CreateSubKey("Other");
        previous.SetValue("Unknown", "keep");
        previous.SetValue("ClassicWindowSize", new byte[] { 1, 2 });
        previous.SetValue("WatchMode", 0);
        current.SetValue("WatchMode", 1);
        previous.SetValue("PreviewMuted", 1);
        current.SetValue("PreviewMuted", 1);
        previous.SetValue("WindowSize", "%TEMP%", RegistryValueKind.ExpandString);
        for (int i = 0; i < 2; i++) UserDataMigration.MigrateSettings(Old, New);
        Assert.AreEqual("keep", previous.GetValue("Unknown"));
        Assert.IsNull(current.GetValue("Unknown"));
        Assert.IsNull(current.GetValue("ClassicWindowSize"));
        Assert.AreEqual(1, previous.SubKeyCount);
        Assert.AreEqual(0, previous.GetValue("WatchMode"));
        Assert.AreEqual(1, current.GetValue("WatchMode"));
        Assert.IsNull(previous.GetValue("PreviewMuted"));
        Assert.AreEqual(RegistryValueKind.ExpandString, current.GetValueKind("WindowSize"));
        Assert.AreEqual("%TEMP%", current.GetValue("WindowSize", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
    }

    [TestMethod]
    public void ScanPreferenceSurvivesButOldFingerprintsAreDiscarded()
    {
        string previous = Path.Combine(_local, "SideStage", "StartupInventory");
        new StartupInventory(previous).SavePreferences(new(true));
        File.WriteAllText(Path.Combine(previous, "inventory.json"), """{"Schema":7,"Entries":[],"Packages":{}}""");
        UserDataMigration.MigrateFiles(_local, warning => Assert.Fail(warning));
        var current = new StartupInventory(Path.Combine(_local, "Sidetto", "StartupInventory"));
        Assert.IsTrue(current.Preferences().OnLaunch);
        Assert.IsNull(current.Cached());
        Assert.IsFalse(Directory.Exists(previous));
    }

    [TestMethod]
    public void ReadOnlySourcePreservesAdministratorChoiceBeforeAndAfterCopy()
    {
        StartupElevation.SetEnabled(Old, false);
        Assert.IsFalse(StartupElevation.ReadPreference(New, Old));
        using var previous = Registry.CurrentUser.OpenSubKey(Old)!;
        using var current = Registry.CurrentUser.CreateSubKey(New);
        UserDataMigration.CopySettings(previous, current);
        Assert.IsFalse(StartupElevation.IsEnabled(New));
        Assert.IsFalse(StartupElevation.IsEnabled(Old));
        StartupElevation.SetEnabled(New, true);
        Assert.IsTrue(StartupElevation.ReadPreference(New, Old));
    }

    [TestMethod]
    public void CacheFromPartialMigrationCannotRestoreStaleFingerprint()
    {
        var inventory = new StartupInventory(Path.Combine(_local, "Sidetto", "StartupInventory"));
        var legacy = new StartupEntry("CurrentUser", "Test", "Run (Registry64)", Blocked: true, LegacyGate: true);
        var snapshot = new StartupSnapshot(StartupInventory.Schema, DateTimeOffset.UtcNow, [legacy], []);
        inventory.Remember(snapshot, legacy);
        Assert.IsNull(inventory.Cached());
        inventory.Remember(snapshot, legacy with { LegacyGate = false });
        Assert.IsNotNull(inventory.Cached());
    }

    [TestMethod]
    public void InUseUpdaterKeepsItsFilesTogetherUntilNextLaunch()
    {
        string relative = Path.Combine("Updates", new string('b', 64));
        string previous = Directory.CreateDirectory(Path.Combine(_local, "SideStage", relative)).FullName;
        string current = Path.Combine(_local, "Sidetto", relative);
        string worker = Path.Combine(previous, "SideStage.Updater.exe");
        File.WriteAllText(worker, "worker");
        File.WriteAllText(Path.Combine(previous, "install.log"), "test");
        File.WriteAllText(Path.Combine(previous, "SideStage-0.3.0-beta.6-Setup-x64.exe"), "fixture");
        using (File.OpenRead(worker))
            UserDataMigration.MigrateFiles(_local, warning => Assert.Fail(warning));
        Assert.IsFalse(Directory.Exists(current));
        Assert.HasCount(3, Directory.GetFiles(previous));
        UserDataMigration.MigrateFiles(_local, warning => Assert.Fail(warning));
        Assert.IsFalse(Directory.Exists(previous));
        Assert.HasCount(3, Directory.GetFiles(current));
    }

    [TestMethod]
    public void LockedLogsRetryAndUnrecognizedFilesStayPut()
    {
        string logs = Directory.CreateDirectory(Path.Combine(_local, "WinChildDesk", "Logs")).FullName;
        string cache = Path.Combine("Updates", new string('a', 64));
        string updates = Directory.CreateDirectory(Path.Combine(_local, "SideStage", cache)).FullName;
        string log = $"preview-20261219-123456-{Guid.NewGuid():N}.log";
        string package = "SideStage-0.3.0-Setup-x64.exe";
        string next = Directory.CreateDirectory(Path.Combine(_local, "Sidetto", cache)).FullName;
        File.WriteAllText(Path.Combine(logs, log), "test");
        File.WriteAllText(Path.Combine(logs, "custom.log"), "keep");
        File.WriteAllText(Path.Combine(updates, package), "fixture");
        File.WriteAllText(Path.Combine(updates, "install.log"), "old");
        File.WriteAllText(Path.Combine(next, "install.log"), "new");
        File.WriteAllText(Path.Combine(updates, "custom.exe"), "keep");
        var warnings = new List<string>();
        using (File.Open(Path.Combine(logs, log), FileMode.Open, FileAccess.Read, FileShare.None))
            UserDataMigration.MigrateFiles(_local, warnings.Add);
        Assert.HasCount(1, warnings);
        Assert.IsTrue(File.Exists(Path.Combine(logs, log)));
        UserDataMigration.MigrateFiles(_local, warning => Assert.Fail(warning));
        Assert.AreEqual("test", File.ReadAllText(Path.Combine(_local, "Sidetto", "Logs", log)));
        Assert.AreEqual("fixture", File.ReadAllText(Path.Combine(next, package)));
        Assert.AreEqual("old", File.ReadAllText(Path.Combine(updates, "install.log")));
        Assert.AreEqual("new", File.ReadAllText(Path.Combine(next, "install.log")));
        Assert.AreEqual("keep", File.ReadAllText(Path.Combine(updates, "custom.exe")));
        Assert.AreEqual("keep", File.ReadAllText(Path.Combine(logs, "custom.log")));
    }
}
