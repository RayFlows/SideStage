/*
 * 文件名称：ActivityLogInfoButton.cs
 * 文件职责：将活动日志保留策略和目录入口展示在通用说明气泡中。
 * 数据来源：直接使用当前日志存储的限制，避免提示与真实清理行为不一致。
 */

namespace SideStage.App;

internal sealed class ActivityLogInfoButton : PaperInfoButton
{
    /// <summary>在日志标题旁显示本机活动记录的说明和目录链接。</summary>
    internal ActivityLogInfoButton(Font iconFont, Font bodyFont, Action openDirectory)
        : base(iconFont, bodyFont, "活动日志说明",
            $"这里显示最近 {ActivityLogStore.VisibleEntries} 条记录。文件保留 {ActivityLogStore.RetentionDays} 天，" +
            $"超过 {ActivityLogStore.TotalBytes / (1024 * 1024)} MiB 或 {ActivityLogStore.MaxFiles} 个文件时优先清理最早的记录。",
            "打开完整日志文件夹", openDirectory) { }
}
