/*
 * 文件职责：核对验证前的账户格式，覆盖本机账户、域账户和邮箱形式。
 * 测试只拆分字符串，无需向 Windows 提交登录请求。
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SideStage.Windows.Platform.Windows;

namespace SideStage.Core.Tests.Platform.Windows;

/// <summary>检查每次验证只选用用户指定的账户范围。</summary>
[TestClass]
public sealed class WindowsChildSessionCredentialVerifierTests
{
    /// <summary>单独填域与把域放在账户名前面应当指向同一账户。</summary>
    [TestMethod]
    [DataRow("TestUser", "", "TestUser", ".")]
    [DataRow(@".\TestUser", "", "TestUser", ".")]
    [DataRow(@"EXAMPLE\TestUser", "", "TestUser", "EXAMPLE")]
    [DataRow("TestUser", "EXAMPLE", "TestUser", "EXAMPLE")]
    [DataRow("test@example.org", "", "test@example.org", null)]
    [DataRow(@"MicrosoftAccount\test@example.org", "", "test@example.org", "MicrosoftAccount")]
    public void ResolveAccount_PreservesScope(string input, string domain, string expectedUser, string? expectedDomain)
    {
        var actual = WindowsChildSessionCredentialVerifier.ResolveAccount(input, domain);
        Assert.AreEqual(expectedUser, actual.User);
        Assert.AreEqual(expectedDomain, actual.Domain);
    }

    /// <summary>含有重复域或缺少字段时直接提醒用户修改，不向 Windows 猜测提交。</summary>
    [TestMethod]
    [DataRow(@"EXAMPLE\TestUser", "EXAMPLE")]
    [DataRow(@"\TestUser", "")]
    [DataRow(@"EXAMPLE\", "")]
    [DataRow(@"EXAMPLE\OTHER\TestUser", "")]
    [DataRow("TestUser", @"EXAMPLE\TestUser")]
    public void ResolveAccount_RejectsAmbiguousNames(string input, string domain)
    {
        Assert.ThrowsExactly<ArgumentException>(() => WindowsChildSessionCredentialVerifier.ResolveAccount(input, domain));
    }
}
