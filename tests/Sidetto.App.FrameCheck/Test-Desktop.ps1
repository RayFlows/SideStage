<#
.SYNOPSIS
    按顺序运行不依赖真实子会话的 Windows 桌面回归，记录每个场景的退出码、输出和验收截图。
.DESCRIPTION
    先构建 Release。必须在可交互且未锁定的桌面运行，期间不要操作键鼠。
    不调用真实 RDP 登录、注销、代理投递或启动项写入用例。结果保存在 artifacts/checks/desktop。
.PARAMETER Case
    只复测指定的本地场景；未指定时按顺序执行全部。拒绝未知场景及联机选项。
.PARAMETER TimeoutSeconds
    单个场景的时间上限。超时只结束本次创建的验收进程，记录失败并继续后续场景。
#>
#requires -Version 7.0
[CmdletBinding()]
param([string[]] $Case, [ValidateRange(1,600)] [int] $TimeoutSeconds = 90)
$ErrorActionPreference = 'Stop'
$exe = (Get-Item -LiteralPath "$PSScriptRoot/bin/Release/net10.0-windows/Sidetto.App.FrameCheck.exe").FullName
$run = Join-Path $PSScriptRoot "../../artifacts/checks/desktop/$([guid]::NewGuid().ToString('N'))"
$run = (New-Item -ItemType Directory -Path $run).FullName
Write-Host "验收记录：$run"

# 不并行操作窗口。可选的截图路径只传给明确接受该参数的场景。
$images = 'first-use','settings','settings-entry','wing-resize','home-layout','home-session','drawer-layout','dpi-cycle','privilege-drawer','uu-settings','reconnect',
    'credential-reminder','credential-save','paper-dialogs','update-window','hotkey-appearance','shortcut-feedback'
$cases = $images + @('project-notices','rdp-activity-log','preview-preferences','drawer-memory','check-update-entries','startup-inventory',
    'caption-buttons','settings-hotkey','window-mouse-capture','check-camera-metric','resize',
    'horizontal','vertical','surface','drawer-jump','connected-resize','corners')
if ($Case) {
    foreach ($item in $Case) {
        if ($cases -cnotcontains $item) { throw "不是本地验收场景：$item" }
    }
    $cases = $Case
}
$results = foreach ($name in $cases) {
    $options = @("--$name")
    if ($name -eq 'project-notices') { $options += Join-Path $run $name }
    if ($images -contains $name) { $options += Join-Path $run "$name.png" }
    if ($name -eq 'corners') { $options = @(Join-Path $run "$name.png") }
    $elapsed = [Diagnostics.Stopwatch]::StartNew()
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    foreach ($option in $options) { $start.ArgumentList.Add($option) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        # 两条管道并行读取，避免错误堆栈填满缓冲区后反过来阻塞被测程序。
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $expired = !$process.WaitForExit($TimeoutSeconds * 1000)
        if ($expired) {
            $process.Kill()
            $process.WaitForExit()
        }
        $code = if ($expired) { 124 } else { $process.ExitCode }
        $output = @($stdout.GetAwaiter().GetResult(), $stderr.GetAwaiter().GetResult())
        if ($expired) { $output += "验收超过 $TimeoutSeconds 秒，已终止本次进程。" }
        $output | Out-File -LiteralPath "$run/$name.log" -Encoding utf8
    }
    finally { $process.Dispose() }
    Write-Host "$name : $code"
    if ($code -ne 0) { $output | Select-Object -Last 8 | Out-Host }
    [pscustomobject]@{ Case = $name; ExitCode = $code; Milliseconds = $elapsed.ElapsedMilliseconds }
}
$results | Export-Csv -LiteralPath "$run/results.csv" -NoTypeInformation -Encoding utf8
$failed = @($results | Where-Object ExitCode -ne 0)
if ($failed.Count) { throw "以下场景未通过：$($failed.Case -join '、')" }
Write-Output "桌面验收通过：$($results.Count) 项。"
