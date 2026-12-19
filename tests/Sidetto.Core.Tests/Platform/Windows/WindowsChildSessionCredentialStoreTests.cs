/*
 * 文件名称：WindowsChildSessionCredentialStoreTests.cs
 * 文件职责：
 *   验证 Sidetto 凭据库对当前 Windows 用户凭据管理器的保存、读取和删除流程。
 *
 * 测试安全边界：
 *   - 每次测试使用随机目标名和固定的虚构密码，不触碰正式凭据条目。
 *   - 测试退出时无论成功失败都会删除其临时通用凭据。
 *   - 不建立 RDP 连接，不创建或注销 Windows 子会话。
 */

using System.Runtime.InteropServices;
using System.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Sidetto.Windows.Platform.Windows;
using Sidetto.Windows.RemoteDesktop;

namespace Sidetto.Core.Tests.Platform.Windows;

/// <summary>
/// 覆盖本机 Windows 凭据管理器的最小往返路径。
/// </summary>
[TestClass]
public sealed class WindowsChildSessionCredentialStoreTests
{
    /// <summary>旧版独有、写入后中断、用户已更新密码三种情况下，都只使用本次创建的虚构条目。</summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("test-old")]
    [DataRow("test-new")]
    public void MigrationIsRepeatableAndDeletionClearsBothTargets(string? saved)
    {
        string id = $"Sidetto.Tests.{Guid.NewGuid():N}";
        var previous = new WindowsChildSessionCredentialStore(id + ".old");
        var current = new WindowsChildSessionCredentialStore(id);
        var combined = new WindowsChildSessionCredentialStore(id, id + ".old");
        using var password = CreateSecureString("test-old");
        using var input = new WindowsChildSessionCredentials("Fixture", "TestDomain", password);
        try
        {
            previous.Save(input);
            Assert.IsTrue(combined.HasSavedCredentials());
            using (var fallback = combined.Read())
            {
                Assert.IsNotNull(fallback);
                Assert.AreEqual("test-old", RevealTestPassword(fallback));
            }
            if (saved != null)
            {
                using var changed = CreateSecureString(saved);
                using var newer = new WindowsChildSessionCredentials("Fixture", "TestDomain", changed);
                current.Save(newer);
            }
            combined.MigrateLegacyEntry();
            combined.MigrateLegacyEntry();
            Assert.AreEqual(saved == "test-new", previous.HasSavedCredentials());
            using var actual = current.Read();
            Assert.IsNotNull(actual);
            Assert.AreEqual("Fixture", actual.UserName);
            Assert.AreEqual("TestDomain", actual.Domain);
            Assert.AreEqual(saved ?? "test-old", RevealTestPassword(actual));
            combined.Delete();
            combined.MigrateLegacyEntry();
            Assert.IsFalse(combined.HasSavedCredentials());
        }
        finally
        {
            previous.Delete();
            current.Delete();
        }
    }

    /// <summary>
    /// 验证账户信息和密码可通过 Windows 凭据管理器保存、重读并删除。
    /// </summary>
    [TestMethod]
    public void SaveReadAndDelete_RoundTripsCredential()
    {
        string targetName = $"Sidetto.Tests.{Guid.NewGuid():N}";
        WindowsChildSessionCredentialStore store = new(targetName);
        using SecureString inputPassword = CreateSecureString("Test-Only-Password-42!");
        using WindowsChildSessionCredentials input = new("TestUser", "TestDomain", inputPassword);

        try
        {
            store.Save(input);

            using WindowsChildSessionCredentials? actual = store.Read();
            Assert.IsNotNull(actual);
            Assert.AreEqual("TestUser", actual.UserName);
            Assert.AreEqual("TestDomain", actual.Domain);
            Assert.AreEqual("Test-Only-Password-42!", RevealTestPassword(actual));

            store.Delete();
            Assert.IsNull(store.Read());
        }
        finally
        {
            store.Delete();
        }
    }

    /// <summary>
    /// 为测试凭据构造 SecureString。
    /// </summary>
    /// <param name="value">虚构的测试密码。</param>
    /// <returns>只读的受保护字符串。</returns>
    private static SecureString CreateSecureString(string value)
    {
        SecureString result = new();
        foreach (char character in value)
        {
            result.AppendChar(character);
        }

        result.MakeReadOnly();
        return result;
    }

    /// <summary>
    /// 在测试断言边界读取密码，并立即释放非托管临时缓冲区。
    /// </summary>
    /// <param name="credentials">刚从临时测试目标名读取的凭据。</param>
    /// <returns>仅供固定测试数据比较的临时字符串。</returns>
    private static string RevealTestPassword(WindowsChildSessionCredentials credentials)
    {
        using SecureString password = credentials.CopyPassword();
        IntPtr pointer = Marshal.SecureStringToBSTR(password);
        try
        {
            return Marshal.PtrToStringBSTR(pointer);
        }
        finally
        {
            Marshal.ZeroFreeBSTR(pointer);
        }
    }
}
