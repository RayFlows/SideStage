/*
 * 文件职责：验证更新设置独立于窗口，并兼容旧版用户偏好和版本跳过记录。
 * 隔离约定：全部测试使用一次性用户注册表子项，不向发布源发出请求。
 */
using Microsoft.Win32;

namespace SideStage.App.Tests;

/// <summary>覆盖首次启动、跨版本升级和不同窗口修改不同选项。</summary>
[TestClass]
public sealed class UpdatePreferencesTests
{
    private readonly string _path = $@"Software\SideStage.Tests\{Guid.NewGuid():N}";
    private static readonly ReleaseVersion Stable = ReleaseVersion.Parse("0.2.1")!;
    private static readonly ReleaseVersion Beta = ReleaseVersion.Parse("0.2.2-beta.1")!;

    /// <summary>仅删除本轮测试创建的临时偏好。</summary>
    [TestCleanup]
    public void Cleanup() => Registry.CurrentUser.DeleteSubKey(_path, false);

    /// <summary>不同窗口共用已读记录，较早的确认保留较新的时间，更新渠道和跳过版本独立保存。</summary>
    [TestMethod]
    public void NoticeReadStateSurvivesRestartAndUpdateChoices()
    {
        var first = new UpdatePreferences(_path);
        first.SetStartup(false);
        first.Skip(Beta.Text);
        const long published = 2_400_000_000L;
        Assert.IsFalse(first.HasReadNotice(published));
        first.AcknowledgeNotice(published);
        var next = new UpdatePreferences(_path);
        next.AcknowledgeNotice(published - 1);
        Assert.IsTrue(next.HasReadNotice(published));
        Assert.IsFalse(next.HasReadNotice(published + 1));
        Assert.IsFalse(next.CheckOnStartup());
        Assert.IsTrue(next.IsSkipped(Beta.Text));
    }

    /// <summary>离线版读取已有订阅，切换下载源和跳过版本分别保存。损坏的下载源记录回退到 CNB。</summary>
    [TestMethod]
    public void SourceSurvivesOfflineAndChannelChanges()
    {
        var preferences = new UpdatePreferences(_path);
        Assert.IsFalse(preferences.ReceivePrereleases(null));
        Assert.IsTrue(preferences.PreferDomesticSource());
        preferences.SetDownloadSource(false);
        preferences.Skip(Beta.Text);
        Assert.IsTrue(preferences.ReceivePrereleases(Beta));
        var next = new UpdatePreferences(_path);
        Assert.IsTrue(next.ReceivePrereleases(null));
        Assert.IsFalse(next.PreferDomesticSource());
        next.SetDownloadSource(true);
        Assert.IsTrue(preferences.PreferDomesticSource());
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        key.SetValue("UpdateDownloadSource", "unknown");
        Assert.IsTrue(next.PreferDomesticSource());
        Assert.IsTrue(next.IsSkipped(Beta.Text));
    }

    /// <summary>首次测试版记住订阅，回到正式版仍生效，用户手动关闭后不再被版本覆盖。</summary>
    [TestMethod]
    public void ExplicitChoiceSurvivesChannelChanges()
    {
        var settings = new UpdatePreferences(_path);
        Assert.IsTrue(settings.CheckOnStartup());
        Assert.IsFalse(settings.ReceivePrereleases(Stable));
        Assert.IsTrue(settings.ReceivePrereleases(Beta));
        var next = new UpdatePreferences(_path);
        Assert.IsTrue(next.ReceivePrereleases(Stable));
        next.SetPrereleases(false);
        settings.SetStartup(false);
        settings.Skip(Beta.Text);
        Assert.IsFalse(next.CheckOnStartup());
        Assert.IsFalse(settings.ReceivePrereleases(Beta));
        Assert.IsTrue(next.IsSkipped(Beta.Text));
        Assert.IsFalse(next.IsSkipped("0.2.2-beta.2"));
    }

    /// <summary>按旧版实际使用的名称和类型写入，确认读取正常且保存时不会覆盖其他模块。</summary>
    [TestMethod]
    public void ReadsLegacyValuesAndPreservesNeighbors()
    {
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        key.SetValue("CheckUpdatesOnStartup", 0, RegistryValueKind.DWord);
        key.SetValue("ReceivePrereleaseUpdates", 1, RegistryValueKind.DWord);
        key.SetValue("SkippedUpdate", "0.2.0");
        key.SetValue("RecoverDisconnectedParentToConsole", 0, RegistryValueKind.DWord);
        var settings = new UpdatePreferences(_path);
        Assert.IsFalse(settings.CheckOnStartup());
        Assert.IsTrue(settings.ReceivePrereleases(Stable));
        Assert.IsTrue(settings.IsSkipped("0.2.0"));
        settings.SetStartup(true);
        settings.SetPrereleases(false);
        settings.Skip(Stable.Text);
        Assert.AreEqual(1, key.GetValue("CheckUpdatesOnStartup"));
        Assert.AreEqual(0, key.GetValue("ReceivePrereleaseUpdates"));
        Assert.AreEqual(Stable.Text, key.GetValue("SkippedUpdate"));
        Assert.IsFalse(RecoveryPreferences.Read(_path));
    }
}
