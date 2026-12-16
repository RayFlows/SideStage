/*
 * 文件职责：统一活动记录的时间戳、级别和文件写入，协调历史分卷维护及打开日志目录。
 * 失败处理：文件不可写时界面仍接收原消息；同一轮持续故障只提示一次，恢复后可再次告警。
 * 生命周期：由宿主在界面线程创建与释放，显示方式由调用方决定。
 */
using System.ComponentModel;
using System.Diagnostics;

namespace SideStage.App;

/// <summary>活动日志统一使用的严重程度，与窗口主题无关。</summary>
internal enum LogLevel { Info, Warning, Error }

/// <summary>管理一个预览实例的活动日志，文件与显示回调使用同一条记录。</summary>
internal sealed class ActivityLog : IDisposable
{
    private readonly string _directory;
    private readonly ActivityLogStore _store;
    private readonly Action<string> _openFolder;
    private readonly Action<string, LogLevel> _display;
    private readonly System.Windows.Forms.Timer _maintenance = new() { Interval = 60 * 60 * 1000 };
    private bool _writeFailed;

    /// <summary>沿用首版日志目录；测试可指定隔离目录和打开方式，不启动资源管理器。</summary>
    internal ActivityLog(string? directory, Action<string>? openFolder, Action<string, LogLevel> display)
    {
        _directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinChildDesk", "Logs");
        _store = new(_directory);
        _openFolder = openFolder ?? OpenFolderInExplorer;
        _display = display;
        _maintenance.Tick += (_, _) => _store.Maintain(DateTime.UtcNow);
        _maintenance.Start();
    }

    /// <summary>先向文件追加，再显示本条消息。文件故障提示直接显示，避免递归写入。</summary>
    internal void Append(string message, LogLevel level)
    {
        DateTime now = DateTime.Now;
        string line = $"[{now:HH:mm:ss}] {level.ToString().ToUpperInvariant()}  {message}";
        try
        {
            _store.Append(line, now.ToUniversalTime());
            _writeFailed = false;
        }
        catch (Exception ex) when (ActivityLogStore.IsFileError(ex))
        {
            if (!_writeFailed) _display($"[{now:HH:mm:ss}] WARNING  本机日志写入失败：{ex.Message}", LogLevel.Warning);
            _writeFailed = true;
        }
        _display(line, level);
    }

    /// <summary>打开实际写入的目录，系统拒绝访问时将错误反馈到活动记录。</summary>
    internal void OpenDirectory()
    {
        try
        {
            Directory.CreateDirectory(_directory);
            _openFolder(_directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            Append($"无法打开日志文件夹：{ex.Message}", LogLevel.Error);
        }
    }

    /// <summary>按 Windows 的文件夹打开方式启动资源管理器。</summary>
    private static void OpenFolderInExplorer(string directory)
    {
        using var explorer = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true, Verb = "open" });
    }

    /// <summary>先停止定时维护，再释放当前分卷的文件句柄。</summary>
    public void Dispose()
    {
        _maintenance.Dispose();
        _store.Dispose();
    }
}
