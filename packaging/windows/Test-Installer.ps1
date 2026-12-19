<#
.SYNOPSIS
    在当前 Windows x64 交互式桌面验收本地 Sidetto 安装包。
.DESCRIPTION
    使用一次性目录，验证首次安装、快捷方式、首页启动、代理握手、重复安装和卸载。
    单包模式仅适用于没有 SideStage 的机器；跨版模式重新封装真实负载并隔离安装标识与
    快捷方式，首页由同一份源码编译的验收宿主加载，避免试装迁移开发机上的配置和凭据。
    不发送点击或按键，不连接子会话。
.PARAMETER Installer
    由同目录 Build-Installer.ps1 生成的可信安装包。验收记录保存在 artifacts/checks/installer。
.PARAMETER PreviousInstaller
    指定上一版可信安装包时，同时验证旧版文件迁移。需要 Iscc 和 Unpacker（innounp）。
#>
[CmdletBinding(DefaultParameterSetName='CleanMachine')]
param([Parameter(Mandatory)][string] $Installer,
    [Parameter(Mandatory, ParameterSetName='IsolatedUpgrade')][string] $PreviousInstaller,
    [Parameter(Mandatory, ParameterSetName='IsolatedUpgrade')][string] $Unpacker,
    [Parameter(Mandatory, ParameterSetName='IsolatedUpgrade')][string] $Iscc)
$ErrorActionPreference = 'Stop'
$isolated = $PSCmdlet.ParameterSetName -eq 'IsolatedUpgrade'
$root = (Get-Item -LiteralPath "$PSScriptRoot/../..").FullName
$id = [guid]::NewGuid().ToString()
$run = Join-Path $root "artifacts/checks/installer/$id"
$dir = Join-Path $run 'Sidetto 试装'
$setup = (Get-Item -LiteralPath $Installer).FullName
$releaseId = '28C18EA6-CBC7-4C56-AFC2-A5307EAD9573'
$identity = if ($isolated) { $id } else { $releaseId }
$key = "Software\Microsoft\Windows\CurrentVersion\Uninstall\{$identity}_is1"
$userKey = "HKCU:\$key"
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Sidetto.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Sidetto.lnk'
$defaultDir = Join-Path $env:LOCALAPPDATA 'Programs/Sidetto'
if ($isolated) {
    $shortcut = Join-Path $run 'links/start/Sidetto.lnk'
    $desktop = Join-Path $run 'links/desktop/Sidetto.lnk'
    $defaultDir = $run
    $project = Join-Path $root 'tests/Sidetto.App.FrameCheck'
    # 独立配置避免覆盖开发者当前正在使用的 Debug 窗口。
    & dotnet build $project -c InstallerCheck --nologo | Out-Host
    if ($LASTEXITCODE) { throw '隔离恢复负载构建失败。' }
    $fixtureRunner = (Get-Item -LiteralPath "$project/bin/InstallerCheck/net10.0-windows/Sidetto.App.FrameCheck.exe").FullName
}
if (-not [Environment]::Is64BitProcess) { throw '请使用 64 位 PowerShell，以核对正确的卸载记录。' }
foreach ($existing in @($userKey, "HKLM:\$key", $shortcut, $desktop, $defaultDir)) {
    if (Test-Path -LiteralPath $existing) { throw "已存在正式安装或快捷方式，跳过验收，不会覆盖：$existing" }
}

$exe = Join-Path $dir 'SideStage.exe'
$idleTitle = "Sidetto $([char]0x2014) 本窗口未连接"
$null = New-Item -ItemType Directory -Path $run

<#
.SYNOPSIS
    从可信安装包直接解出 {app}，只替换试装标识、路径与快捷方式后重新封装。
    不启动原安装包；若配方仍含正式标识或用户快捷方式常量则中止。
#>
function New-IsolatedSetup([string] $Package, [string] $Name) {
    $sourceDir = Join-Path $run $Name
    $null = New-Item -ItemType Directory -Path $sourceDir
    # 新包用受信的程序集资源保存原始 Inno 向导。旧包可由 innounp 直接解包。
    try { $entryAssembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Package)) }
    catch [BadImageFormatException] { $entryAssembly = $null }
    if ($entryAssembly) {
        $inner = $entryAssembly.GetManifestResourceStream('SideStage.InnoSetup')
        if (!$inner) { throw '安装入口中缺少 Inno 负载。' }
        $Package = Join-Path $sourceDir 'wizard.exe'
        try {
            $output = [IO.File]::Open($Package, [IO.FileMode]::CreateNew)
            try { $inner.CopyTo($output) } finally { $output.Dispose() }
        } finally { $inner.Dispose() }
    }
    & $Unpacker -x -q -b "-d$sourceDir" $Package '{app}\*' | Out-Null
    if ($LASTEXITCODE) { throw "无法解出 $Name 安装负载。" }
    $payload = Join-Path $sourceDir '{app}'
    $info = (Get-Item -LiteralPath (Join-Path $payload 'SideStage.exe')).VersionInfo
    $product = if ($Name -eq 'previous' -and $info.ProductName -ne 'Sidetto') { 'SideStage' } else { 'Sidetto' }
    if ($Name -eq 'current' -and $info.ProductName -cne 'Sidetto') { throw '新版主程序产品名与安装向导不一致。' }
    $version = ($info.ProductVersion -split '\+')[0]
    if ($version -notmatch '^\d+\.\d+\.\d+(?:-(alpha|beta|rc)\.\d+)?$') { throw "不支持的版本：$version" }
    $recipe = Join-Path $sourceDir 'fixture.iss'
    $definition = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Sidetto.iss')).Replace($releaseId, $id).
        Replace('{userprograms}', (Join-Path $run 'links/start')).Replace('{userdesktop}', (Join-Path $run 'links/desktop')).
        Replace('{localappdata}\Programs\{#ProductName}', $dir).Replace('..\..\assets\branding\Sidetto.ico', (Join-Path $root 'assets/branding/Sidetto.ico'))
    # 装卸真实发行负载，只有恢复命令重定向到同一套代码的独立启动登记。
    $definition = $definition.Replace("Args := '--restore-startup-items'", "Args := '--startup-uninstall-fixture restore $id'").
        Replace("Exec(ExpandConstant('{app}\{#FilePrefix}.exe'), Args", "Exec('$($fixtureRunner.Replace("'","''"))', Args")
    if (!$definition.Contains("AppId={{$id}") -or $definition.Contains($releaseId) -or $definition.Contains('--restore-startup-items') -or
        !$definition.Contains("--startup-uninstall-fixture restore $id") -or !$definition.Contains($fixtureRunner.Replace("'","''")) -or
        $definition -match '\{user(desktop|programs)\}') {
        throw '隔离配方仍可能影响正式安装。'
    }
    [IO.File]::WriteAllText($recipe, $definition, [Text.UTF8Encoding]::new($true))
    $language = Join-Path $root 'artifacts/tooling/ChineseSimplified-6.5.4.isl'
    & $Iscc /Q "/DProductName=$product" "/DAppVersion=$version" "/DFileVersion=$(($version -split '-')[0]).0" "/DPublishDir=$payload" `
        "/DOutputDirPath=$sourceDir" "/DChineseMessages=$language" "/DLegacyManifest=$PSScriptRoot/LegacyFlatFiles.sha256" $recipe | Out-Host
    if ($LASTEXITCODE) { throw '隔离安装包编译失败。' }
    return (Get-Item -LiteralPath (Join-Path $sourceDir "SideStage-$version-Setup-x64.exe")).FullName
}

<#
.SYNOPSIS
    仅让本次安装的代理回传一次性管道令牌；不发送截图或启动请求，不接触真实子会话。
#>
function Test-AgentHandshake {
    $nonce = [guid]::NewGuid().ToString('N')
    $pipe = [IO.Pipes.NamedPipeServerStream]::new("SideStage.Trial.$nonce", [IO.Pipes.PipeDirection]::InOut, 1,
        [IO.Pipes.PipeTransmissionMode]::Byte, [IO.Pipes.PipeOptions]::Asynchronous -bor [IO.Pipes.PipeOptions]::CurrentUserOnly)
    $agent = $null
    $timeout = [Threading.CancellationTokenSource]::new(15000)
    try {
        $agent = Start-Process -FilePath (Join-Path $dir 'SideStage.SessionAgent.exe') -WorkingDirectory $dir `
            -ArgumentList "--pipe-name SideStage.Trial.$nonce --authentication-token $nonce" -WindowStyle Hidden -PassThru
        $pipe.WaitForConnectionAsync($timeout.Token).GetAwaiter().GetResult()
        $expected = [Text.Encoding]::UTF8.GetBytes("`"$nonce`"")
        $frame = [byte[]]::new(4 + $expected.Length)
        $read = 0
        while ($read -lt $frame.Length) {
            $count = $pipe.ReadAsync($frame, $read, $frame.Length - $read, $timeout.Token).GetAwaiter().GetResult()
            if (!$count) { throw '代理提前断开。' }
            $read += $count
        }
        if ([BitConverter]::ToInt32($frame, 0) -ne $expected.Length -or
            [Text.Encoding]::UTF8.GetString($frame, 4, $expected.Length) -cne "`"$nonce`"") { throw '代理握手响应不符。' }
    } finally {
        $pipe.Dispose()
        $timeout.Dispose()
        if ($agent) {
            try { if (!$agent.WaitForExit(20000)) { throw '管道关闭后试装代理未退出。' } }
            finally { $agent.Dispose() }
        }
    }
}

<#
.SYNOPSIS
    同步执行安装或卸载，拒绝非零退出码，保留安装器日志供定位。
#>
function Invoke-Setup([string] $File, [string] $Arguments) {
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    try {
        if ($process.ExitCode -ne 0) { throw "安装器退出码：$($process.ExitCode)，验收记录：$run" }
    }
    finally { $process.Dispose() }
}

<#
.SYNOPSIS
    从当前用户的卸载记录读取卸载器；只有安装位置和卸载程序均属于本次随机测试目录才允许使用。
#>
function Get-OwnedUninstaller {
    $entry = Get-ItemProperty -LiteralPath $userKey
    $location = [IO.Path]::GetFullPath($entry.InstallLocation).TrimEnd('\')
    $uninstaller = [IO.Path]::GetFullPath($entry.UninstallString.Trim('"'))
    if ($location -ne $dir -or [IO.Path]::GetDirectoryName($uninstaller) -ne $dir -or
        [IO.Path]::GetFileName($uninstaller) -notmatch '^unins[0-9]{3}\.exe$' -or
        -not (Test-Path -LiteralPath $uninstaller -PathType Leaf)) {
        throw "卸载记录不属于本次验收，停止操作：$uninstaller"
    }
    return $uninstaller
}

<#
.SYNOPSIS
    验证开始菜单目标和安装所有权，并确认默认未创建桌面图标。
.OUTPUTS
    返回快捷方式解析出的主程序绝对路径，只用此路径启动验收窗口。
#>
function Get-InstalledEntry([string] $Product = 'Sidetto', [switch] $DesktopIcon) {
    $null = Get-OwnedUninstaller
    $startLink = Join-Path (Split-Path $shortcut) "$Product.lnk"
    $desktopLink = Join-Path (Split-Path $desktop) "$Product.lnk"
    $target = $exe
    $entry = Get-ItemProperty -LiteralPath $userKey
    if (!$entry.DisplayName.StartsWith($Product) -or $entry.DisplayIcon -ne $target) { throw '卸载项名称或图标不匹配。' }
    $shell = New-Object -ComObject WScript.Shell
    try {
        $link = $shell.CreateShortcut($startLink)
        if (-not (Test-Path -LiteralPath $startLink -PathType Leaf) -or $link.TargetPath -ne $target -or
            $link.WorkingDirectory -ne $dir -or $link.Arguments -or (Test-Path -LiteralPath $desktopLink) -ne [bool]$DesktopIcon -or
            ($DesktopIcon -and $shell.CreateShortcut($desktopLink).TargetPath -ne $target)) {
            throw '快捷方式的目标、启动参数、工作目录或默认桌面图标状态与试装预期不符。'
        }
        return $link.TargetPath
    }
    finally {
        if ($link) { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
        $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    }
}

$quiet = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
$installArgs = "$quiet /LANG=zhcn /DIR=`"$dir`""
$oldSetup = $null
if ($isolated) {
    $oldSetup = New-IsolatedSetup (Get-Item -LiteralPath $PreviousInstaller).FullName 'previous'
    $setup = New-IsolatedSetup $setup 'current'
}
$app = $null
try {
    Invoke-Setup $setup "$installArgs /LOG=`"$run/install.log`""
    & (Join-Path $PSScriptRoot 'Test-PublishLayout.ps1') -Directory $dir -Layout Installed
    $entryPoint = Get-InstalledEntry
    $firstUninstaller = Get-OwnedUninstaller
    Write-Output '首次安装：当前用户卸载记录、开始菜单入口和默认图标选项通过。'

    # 正式入口即使指定 --standard 也会迁移真实用户数据。跨版模式使用独立的配置、凭据目标名和会话状态。
    $homeHost = if ($isolated) { $fixtureRunner } else { $entryPoint }
    $homeArguments = if ($isolated) { "--installer-home $id" } else { '--standard' }
    $app = Start-Process -FilePath $homeHost -ArgumentList $homeArguments -WorkingDirectory $dir -PassThru -WindowStyle Minimized
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 200
        $app.Refresh()
        if ($app.HasExited) { throw "首页未完成启动，程序退出码：$($app.ExitCode)" }
    } until ($app.MainWindowTitle -eq $idleTitle -or [DateTime]::UtcNow -ge $deadline)
    if ($app.MainWindowTitle -ne $idleTitle) { throw '未找到本次安装程序的未连接首页。' }
    if ($app.MainModule.FileName -ne $homeHost) { throw '当前窗口不属于本轮验收。' }
    Test-AgentHandshake
    Write-Output "首页启动：$($app.MainWindowTitle)；宿主 $homeHost；试装代理握手通过。"
    if (-not $app.CloseMainWindow() -or -not $app.WaitForExit(10000) -or $app.ExitCode -ne 0) {
        throw '未连接首页未正常退出。'
    }

    if ($isolated) {
        # 用户可以另外创建一个仍叫 SideStage 的入口。重装 Sidetto 时应保留它。
        $extraShortcut = Join-Path $run 'links/start/SideStage.lnk'
        Copy-Item -LiteralPath $shortcut -Destination $extraShortcut
    }
    Invoke-Setup $setup "$installArgs /LOG=`"$run/reinstall.log`""
    if ($isolated) {
        if (!(Test-Path -LiteralPath $extraShortcut)) { throw '重装误删了用户创建的同名快捷方式。' }
        Remove-Item -LiteralPath $extraShortcut
    }
    $null = Get-InstalledEntry
    if ((Get-OwnedUninstaller) -ne $firstUninstaller) { throw '重复安装没有复用原有卸载记录。' }
    Write-Output '重复安装：复用了同一目录、快捷方式和卸载记录。'
    if ($isolated) {
        Invoke-Setup (Get-OwnedUninstaller) "$quiet /LOG=`"$run/before-upgrade.log`""
        if ((Test-Path -LiteralPath $userKey) -or (Test-Path -LiteralPath $exe)) { throw '未回到干净的试装状态。' }
        Invoke-Setup $oldSetup "$installArgs /TASKS=desktopicon /LOG=`"$run/previous.log`""
        $oldProduct = if ((Get-Item -LiteralPath $exe).VersionInfo.ProductName -eq 'Sidetto') { 'Sidetto' } else { 'SideStage' }
        $null = Get-InstalledEntry -Product $oldProduct -DesktopIcon
        $legacyCount = @(Get-ChildItem -LiteralPath $dir -File -Filter '*.dll').Count
        Invoke-Setup $setup "$quiet /LOG=`"$run/upgrade.log`""
        if (!(Select-String -LiteralPath "$run/upgrade.log" -SimpleMatch 'SideStage mode: update' -Quiet)) { throw '未进入覆盖升级分支。' }
        $null = Get-InstalledEntry -DesktopIcon
        if ((Test-Path -LiteralPath "$run/links/start/SideStage.lnk") -or
            (Test-Path -LiteralPath "$run/links/desktop/SideStage.lnk")) { throw '升级后残留了旧快捷方式。' }
        & (Join-Path $PSScriptRoot 'Test-PublishLayout.ps1') -Directory $dir -Layout Installed
        Write-Output "真实旧负载升级通过。升级前顶层 DLL 数量为 $legacyCount，新安装布局已校验。"
        & $fixtureRunner --startup-uninstall-fixture prepare $id
        if ($LASTEXITCODE) { throw '未能建立隔离启动项。' }
        $verifyStartup = $true
    }
}
finally {
    # 只关闭自己启动且仍未连接的首页。如用户已接管窗口，不中断会话，不强制终止进程。
    if ($app) {
        $app.Refresh()
        if (-not $app.HasExited -and $app.MainWindowTitle -eq $idleTitle) {
            $null = $app.CloseMainWindow()
            $null = $app.WaitForExit(10000)
        }
    }
    if ((-not $app -or $app.HasExited) -and (Test-Path -LiteralPath $userKey)) {
        Invoke-Setup (Get-OwnedUninstaller) "$quiet /LOG=`"$run/uninstall.log`""
        if ($verifyStartup) {
            & $fixtureRunner --startup-uninstall-fixture verify $id
            if ($LASTEXITCODE) { throw '通过安装器卸载后，原程序的启动项未恢复。' }
            Write-Output '从 Windows 卸载入口恢复了原启动命令和注册表类型。'
        }
    }
    if ($app) { $app.Dispose() }
}

# 卸载程序可能交由临时副本清理自身，等待文件和注册项实际消失再报告通过。
$deadline = [DateTime]::UtcNow.AddSeconds(15)
do {
    $remaining = @(@($dir, $userKey, $shortcut, $desktop) | Where-Object { Test-Path -LiteralPath $_ })
    if ($remaining.Count -eq 0) { break }
    Start-Sleep -Milliseconds 200
} while ([DateTime]::UtcNow -lt $deadline)
if ($remaining.Count) { throw "卸载未清理以下项目：$($remaining -join '；')" }
Write-Output "卸载通过，临时安装已移除。验收记录：$run"
