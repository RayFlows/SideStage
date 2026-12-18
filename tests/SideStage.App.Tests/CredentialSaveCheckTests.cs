/*
 * 文件职责：检查保存登录凭据时的错误说明，确保账户限制、密码错误和验证服务不可用各有对应的处理。
 * 测试数据仅包含 Windows 错误码，不访问真实账户。
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SideStage.App.Tests;

[TestClass]
public sealed class CredentialSaveCheckTests
{
    /// <summary>明确的失败和未知错误都保留原凭据，只有登录信息不匹配时才提示 PIN。</summary>
    [TestMethod]
    [DataRow(1326, "账户名或密码")]
    [DataRow(86, "大小写")]
    [DataRow(1317, "找不到")]
    [DataRow(1909, "锁定")]
    [DataRow(1331, "禁用")]
    [DataRow(1330, "更改密码")]
    [DataRow(1907, "更改密码")]
    [DataRow(1793, "过期")]
    [DataRow(1355, "所属域")]
    [DataRow(1327, "登录方式")]
    [DataRow(50001, "50001")]
    public void FailedCheckKeepsOldEntry(int code, string reason)
    {
        var (message, canContinue) = CredentialSaveCheck.Explain(code);
        Assert.IsFalse(canContinue);
        StringAssert.Contains(message, reason);
        Assert.AreEqual(code is 1326 or 86, message.Contains("PIN"));
    }

    /// <summary>登录服务器暂时不可用，或系统禁止这种验证方式时，由用户确认是否继续。</summary>
    [TestMethod]
    [DataRow(1311, "登录服务器")]
    [DataRow(1385, "登录策略")]
    public void UnavailableCheckRequiresConfirmation(int code, string reason)
    {
        var (message, canContinue) = CredentialSaveCheck.Explain(code);
        Assert.IsTrue(canContinue);
        StringAssert.Contains(message, reason);
        Assert.IsFalse(message.Contains("PIN"));
    }
}
