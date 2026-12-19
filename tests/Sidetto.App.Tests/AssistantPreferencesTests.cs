/*
 * 文件职责：在隔离的注册表路径中检查助手的默认设置和重启后保留的选择。
 */
using Microsoft.Win32;

namespace Sidetto.App.Tests;

[TestClass]
public sealed class AssistantPreferencesTests
{
    [TestMethod]
    public void RememberAssistantIndependentlyOfRemoteSettings()
    {
        string path = $@"Software\Sidetto.Tests\{Guid.NewGuid():N}";
        try
        {
            Assert.AreEqual(new AssistantPreferences(true, true), AssistantPreferences.Read(path));
            AssistantPreferences.WriteAllowRestore(path, false);
            Assert.AreEqual(new AssistantPreferences(true, false), AssistantPreferences.Read(path));
            AssistantPreferences.WriteEnabled(path, false);
            Assert.AreEqual(new AssistantPreferences(false, false), AssistantPreferences.Read(path));
            AssistantPreferences.WriteEnabled(path, true);
            Assert.AreEqual(new AssistantPreferences(true, false), AssistantPreferences.Read(path));
            AssistantPreferences.WriteAllowRestore(path, true);
            Assert.AreEqual(new AssistantPreferences(true, true), AssistantPreferences.Read(path));
            Assert.IsFalse(RemoteControlPreferences.Read(path).Enabled);
            Assert.IsFalse(ToDeskPreferences.Read(path));
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: true)!;
            key.SetValue("ChildAssistantAllowRestore", "1", RegistryValueKind.String);
            Assert.IsFalse(AssistantPreferences.Read(path).AllowRestore);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }
}
