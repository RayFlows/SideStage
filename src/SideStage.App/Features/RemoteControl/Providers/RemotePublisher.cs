/*
 * 文件职责：核实远控软件的 Windows 数字签名及发布者。
 * 检查范围：仅使用本机信任信息，不弹出系统对话框。遇到未知发布者或无法验证的文件时跳过恢复。
 * 更新处理：按签名中的发布者识别，允许同一发布者换用新的签名证书。
 */
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace SideStage.App;

/// <summary>每款软件单独核对发布者，文件版本信息中的公司名只用作辅助判断。</summary>
internal static class RemotePublisher
{
    internal const string Uu = "NetEase (Hangzhou) Network Co., Ltd";
    internal const string ToDesk = "Hainan YouQu Technology Co., Ltd";
    private static readonly Guid Authenticode = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary>在同一份只读文件上校验签名并读取证书，防止两次查询之间被更新程序替换。</summary>
    internal static bool IsTrusted(string path, string publisher)
    {
        using var file = File.OpenRead(path);
        var info = new TrustFile
        {
            Size = Marshal.SizeOf<TrustFile>(),
            Handle = file.SafeFileHandle.DangerousGetHandle(),
            Path = Marshal.StringToCoTaskMemUni(path)
        };
        nint buffer = 0;
        TrustData data = default;
        try
        {
            buffer = Marshal.AllocHGlobal(info.Size);
            Marshal.StructureToPtr(info, buffer, false);
            data = new TrustData
            {
                Size = Marshal.SizeOf<TrustData>(),
                Ui = 2,               // WTD_UI_NONE
                Subject = 1,          // WTD_CHOICE_FILE
                File = buffer,
                Action = 1,           // WTD_STATEACTION_VERIFY
                Flags = 0x1000        // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            if (WinVerifyTrust(-1, in Authenticode, ref data) != 0 || data.State == 0) return false;
            // 使用刚刚通过校验的那条签名链，避免多签名文件的其他证书参与发布者判断。
            var provider = WTHelperProvDataFromStateData(data.State);
            var signer = provider == 0 ? 0 : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            var entry = signer == 0 ? 0 : WTHelperGetProvCertFromChain(signer, 0);
            if (entry == 0 || Marshal.ReadInt32(entry) < Marshal.SizeOf<CertificateHeader>()) return false;
            var context = Marshal.PtrToStructure<CertificateHeader>(entry).Context;
            if (context == 0) return false;
            using var certificate = new X509Certificate2(context);
            return certificate.GetNameInfo(X509NameType.SimpleName, false) == publisher;
        }
        finally
        {
            if (data.State != 0)
            {
                data.Action = 2; // WTD_STATEACTION_CLOSE
                WinVerifyTrust(-1, in Authenticode, ref data);
            }
            Marshal.FreeHGlobal(buffer);
            Marshal.FreeCoTaskMem(info.Path);
        }
    }

    /// <summary>Windows 的 WINTRUST_FILE_INFO，文件句柄由调用者持有。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile
    {
        internal int Size;
        internal nint Path, Handle, KnownSubject;
    }

    /// <summary>只读取 CRYPT_PROVIDER_CERT 开头的结构大小和证书上下文。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CertificateHeader
    {
        internal int Size;
        internal nint Context;
    }

    /// <summary>Windows 的 WINTRUST_DATA，校验结束后由调用方释放状态。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        internal int Size;
        internal nint Policy, Client;
        internal int Ui, Revocation, Subject;
        internal nint File;
        internal int Action;
        internal nint State, Url;
        internal int Flags, Context;
        internal nint SignatureSettings;
    }

    /// <summary>使用 Windows 的 Authenticode 信任策略校验文件，只有返回零才通过。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint window, in Guid action, ref TrustData data);

    /// <summary>从校验结果读取签名提供方。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint state);

    /// <summary>取得程序签名者，跳过时间戳签名者。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint provider, uint index, bool counter, uint counterIndex);

    /// <summary>取得签名者的证书记录，生命周期由 Windows 校验状态管理。</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint signer, uint index);
}
