/*
 * 文件名称：Program.cs
 * 文件职责：
 *   启动 Sidetto 官方 Windows Forms 桌面应用，分派维护命令并管理进程级服务。
 *
 * 运行约束：
 *   - 使用 STA 线程创建并运行 Windows RDP ActiveX 控件。
 *   - 不在启动时创建、连接、启用或注销任何会话。
 *   - 主窗口按用户的会话恢复偏好处理已连接子会话的远程断开通知。
 */

using System.Security.Principal;
using System.Windows.Forms;
using Sidetto.Windows.Platform.Windows;

namespace Sidetto.App;

/// <summary>
/// Sidetto.App 的进程入口。
/// </summary>
internal static class Program
{
    internal const string DisplayName = "Sidetto";

    /// <summary>为两个预览入口设置同一应用名和多尺寸窗口图标，窗体释放时归还图标资源。</summary>
    internal static void ApplyIdentity(Form window)
    {
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream("Sidetto.App.Sidetto.ico")
            ?? throw new InvalidDataException($"缺少 {DisplayName} 应用图标。");
        Icon icon = new(stream);
        window.Icon = icon;
        window.Text = DisplayName;
        window.Disposed += (_, _) => icon.Dispose();
    }

    /// <summary>
    /// 用户启动时显示预览窗口。处理启用按钮发出的固定命令时，只返回系统操作结果。
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [AssistantLink.Argument, ..]) return AssistantLink.Run(args);
        if (args is [ChildSessionEnableCommand.Argument]) return ChildSessionEnableCommand.EnableOnce();
        string sid;
        string? startupNotice = null;
        bool elevated = StartupElevation.IsAdministrator();
        using (var identity = WindowsIdentity.GetCurrent())
        {
            sid = identity.User?.Value ?? throw new InvalidOperationException("无法识别当前 Windows 用户。");
            if (args.Length == 0 && !elevated)
            {
                try
                {
                    if (DesktopRestart.TryOpenPending(DesktopRestart.UninstallKey, Environment.ProcessPath!, identity)) return 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
                {
                    startupNotice = $"无法通过桌面重启，将按当前用户的启动设置继续。{ex.Message}";
                }
            }
        }
        if (args is ["--restore-startup-items"] or ["--restore-startup-items", "--silent"])
            return RestoreForUninstall(sid, args.Length == 1);
        if (args is ["--authorized-restore", var expected])
            return expected == sid && StartupElevation.IsAdministrator() ? new StartupRegistrations().RestoreAll() : 1;
        // 桌面交接与授权各有独立的失败原因，同时发生时保留两条诊断。
        Action<string> recordNotice = message => startupNotice = startupNotice == null ? message : $"{startupNotice} {message}";
        var route = StartupElevation.Choose(args, elevated, sid,
            () => StartupElevation.IsEnabled(StartupElevation.SettingsKey, recordNotice),
            (classicMode, user) => StartupElevation.Request(classicMode, user, recordNotice));
        if (route == StartupRoute.Exit) return 0;
        if (route == StartupRoute.DifferentAccount) return StartupElevation.DifferentAccountExitCode;
        ApplicationConfiguration.Initialize();
        // 助手、维护命令和等待 UAC 的启动器都不会走到这里。
        UserDataMigration.Run(sid, recordNotice);
        var credentials = new WindowsChildSessionCredentialStore();
        try { credentials.MigrateLegacyEntry(); }
        catch (Exception ex) when (ActivityLogStore.IsFileError(ex) || ex is InvalidDataException or ArgumentException)
        { recordNotice("旧版登录凭据暂时无法迁移，下次启动时会重试。"); }
        // 在后台整理旧更新日志，让首屏显示与用户是否启用联网检查都不影响清理。
        _ = Task.Run(new UpdateDownload().RemoveExpiredLogs);
        // 仅管理员窗口参与登录判定。普通窗口保留已保存的规则，代理在没有监听者时沿用原启动命令。
        using var startupBroker = elevated ? new StartupSessionBroker() : null;
        using var protectedBroker = elevated ? new StartupSessionBroker(ProtectedStartupStore.Location) : null;
        using var previousBroker = elevated && Directory.Exists(StartupRegistrations.LegacyGateDirectory)
            ? new StartupSessionBroker(StartupRegistrations.LegacyGateDirectory) : null;
        using var previousProtectedBroker = elevated && Directory.Exists(ProtectedStartupStore.LegacyLocation)
            ? new StartupSessionBroker(ProtectedStartupStore.LegacyLocation) : null;
        try
        {
            var failures = new StartupRegistrations().MigrateLegacy();
            if (failures.Count > 0) recordNotice($"部分启动项仍沿用旧版登记，下次启动时会重试（{failures.Count} 项）。");
        }
        catch (Exception ex) when (StartupRuleBatch.Recoverable(ex))
        { recordNotice("暂时无法迁移旧版启动项，下次启动时会重试。"); }

        // 两种界面的默认布局不同，分别记住各自的主窗口大小。
        bool classic = args.Contains("--classic");
        using Form window = classic ? new ClassicPreviewForm() : new ParchmentPreviewForm(credentials);
        if (startupNotice != null)
        {
            if (window is ParchmentPreviewForm home) home.AppendLog(startupNotice, LogLevel.Warning);
            else if (window is ClassicPreviewForm classicHome) classicHome.AppendLog(startupNotice);
        }
        WindowSizeMemory.Attach(window, StartupElevation.SettingsKey, classic ? "ClassicWindowSize" : "WindowSize");
        Application.Run(window);
        return 0;
    }

    /// <summary>仅在已有受保护规则且普通恢复未能完成时，通过 Windows 正常授权重试。静默卸载返回失败供上层处理。</summary>
    private static int RestoreForUninstall(string sid, bool interactive)
    {
        int code = new StartupRegistrations().RestoreAll();
        if (code == 0 || !interactive || StartupElevation.IsAdministrator() ||
            (!Directory.Exists(ProtectedStartupStore.Location) && !Directory.Exists(ProtectedStartupStore.LegacyLocation))) return code;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, StartupElevation.ExecutableName))
        { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory };
        start.ArgumentList.Add("--authorized-restore");
        start.ArgumentList.Add(sid);
        try
        {
            using var process = System.Diagnostics.Process.Start(start);
            if (process == null) return 1;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return 1; }
    }
}
