<#
.SYNOPSIS
    离线验收 CNB 发行同步，覆盖上传中断、确认超时、重试上限和补写发行说明。
.DESCRIPTION
    用本地函数代替 Git 和 HTTP。附件只有几行测试文字，写入同步脚本自己的临时目录。
#>
#requires -Version 7.4
param([ValidateSet('SideStage','Sidetto')][string] $Product)
$ErrorActionPreference = 'Stop'
$sync = Join-Path $PSScriptRoot 'Sync-CnbRelease.ps1'
if (!$Product) {
    foreach ($name in 'SideStage','Sidetto') { & $PSCommandPath -Product $name }
    return
}
$installerName = "$Product-1.2.3-Setup-x64.exe"
$fixture = @{ $installerName = 'offline installer'; 'SHA256SUMS.sig' = 'offline signature' }

function Get-FixtureHash([string] $Text) {
    <# 按实际写入临时目录的字节生成发行记录。 #>
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text))).ToLowerInvariant()
}

$fixture['SHA256SUMS.txt'] = "$(Get-FixtureHash $fixture[$installerName])  $installerName"
$assets = foreach ($entry in $fixture.GetEnumerator()) {
    @{ name = $entry.Key; size = $entry.Value.Length; state = 'uploaded'; digest = "sha256:$(Get-FixtureHash $entry.Value)"
       hash_algo = 'sha256'; hash_value = Get-FixtureHash $entry.Value }
}

function git {
    <# 只接受同步脚本使用的三个 Git 操作。 #>
    if ($scenario -like 'check-*') { throw '只读检查调用了 Git。' }
    if ($args[0] -eq 'rev-parse') { return 'a' * 40 }
    if ($args[0] -ne 'fetch' -and $args -notcontains 'push') { throw '意外的 Git 操作。' }
}

function Start-Sleep([int] $Seconds) {
    <# 记录退避时间，测试本身无需等待。 #>
    $state.Wait += $Seconds
}

function Invoke-RestMethod([uri] $Uri, $Headers, $MaximumRedirection, $Authentication, $Token) {
    <# 发行记录只接受测试仓库的标签。 #>
    if ($Uri.Host -eq 'cnb.cool') {
        if ($scenario -notlike 'check-*' -or $MaximumRedirection -ne 0 -or $Authentication -or $Token -or
            $Headers.Authorization -or $Headers.Accept -cne 'application/json') { throw '检查未使用匿名列表入口。' }
        $state.Pages++
        if ($Uri.AbsoluteUri -cne "https://cnb.cool/example/mirror/-/releases?page_size=50&page=$($state.Pages)") {
            throw '检查使用了错误的列表地址。'
        }
        if ($scenario -eq 'check-missing') { return ,@() }
        if ($state.Pages -eq 1) { return ,(@(@{ tag_name = 'v1.0.0' }) * 50) }
        $listed = if ($scenario -eq 'check-incomplete') { @($assets | Where-Object name -CNE 'SHA256SUMS.sig') } else { $assets }
        return ,@(@{ tag_name = 'v1.2.3'; draft = $false; prerelease = $false; assets = $listed })
    }
    if ($Uri.AbsoluteUri -cne 'https://api.github.com/repos/example/source/releases/tags/v1.2.3') { throw '意外的发行来源。' }
    @{ tag_name = 'v1.2.3'; draft = $false; prerelease = $false; assets = $assets; body = '补充说明' }
}

function Invoke-WebRequest([uri] $Uri, $Method, $OutFile, $InFile, $Body, $Headers, [switch] $SkipHttpErrorCheck) {
    <# 通过正式脚本的参数识别下载、申请地址、上传、确认和公开操作，任何其他请求均失败。 #>
    if ($OutFile) {
        $assetName = $Uri.Segments[-1]
        if ($Uri.Host -notin 'cnb.cool','github.com' -or !$fixture.ContainsKey($assetName)) { throw '意外的下载请求。' }
        $data = $fixture[$assetName]
        if ($Uri.Host -eq 'cnb.cool') {
            $state.Reads++
            if ($scenario -in 'mismatch','check-mismatch') { $data = 'changed' }
        }
        [IO.File]::WriteAllText($OutFile, $data)
        return
    }
    if ($scenario -like 'check-*') { throw '只读检查调用了写入接口。' }
    if ($Method -eq 'Put') {
        if ($Headers -or $Uri.Host -ne 'storage.invalid' -or $Uri.Query -cne "?ticket=$($state.Tickets)") {
            throw '未使用独立上传地址。'
        }
        if ((Split-Path $InFile -Leaf) -ceq $installerName) {
            $state.Puts++
            if ($scenario -eq 'timeout' -and $state.Puts -eq 1) { throw [TimeoutException]::new('上传超时') }
            if ($scenario -eq 'unavailable') { throw [Net.Http.HttpRequestException]::new('不可用', $null, 503) }
            if ($scenario -eq 'forbidden') { throw [Net.Http.HttpRequestException]::new('拒绝', $null, 403) }
        }
        return
    }
    if ($Uri.Host -ne 'api.cnb.cool') { throw '意外的 CNB 请求。' }
    $status = 200
    $result = @{}
    if ($Method -eq 'GET') { $result = $state.Release }
    elseif ($Method -eq 'PATCH') {
        $patch = ConvertFrom-Json $Body -AsHashtable
        if ($state.Release.draft -eq $false -and ($patch.Count -ne 1 -or !$patch.Contains('body'))) {
            throw '已发布版本仅可补写说明。'
        }
        if ($state.Release.draft -and $state.Release.assets.Count -ne 3) { throw '附件未齐就发布了草稿。' }
        $state.Patches++
        foreach ($key in $patch.Keys) { $state.Release[$key] = $patch[$key] }
    }
    elseif ($Uri.AbsolutePath.EndsWith('/asset-upload-url')) {
        $state.Tickets++
        $state.Asset = (ConvertFrom-Json $Body).asset_name
        $result = @{ upload_url = "https://storage.invalid/upload?ticket=$($state.Tickets)"
            verify_url = '/example/mirror/-/releases/1/verify' }
    }
    elseif ($Uri.AbsolutePath.EndsWith('/verify')) {
        $state.Release.assets += @($assets | Where-Object name -CEQ $state.Asset)
        if ($scenario -eq 'confirm' -and $state.Asset -eq $installerName) { $status = 504 }
    }
    else { throw '意外的发行操作。' }
    @{ StatusCode = $status; Content = ConvertTo-Json -InputObject $result -Depth 6; Headers = @{ 'Content-Type' = 'application/json' } }
}

$previous = $env:CNB_TOKEN
$readToken = $env:SIDESTAGE_GITHUB_READ_TOKEN
try {
    $env:CNB_TOKEN = 'offline-test'
    $env:SIDESTAGE_GITHUB_READ_TOKEN = $null
    foreach ($scenario in 'timeout','confirm','unavailable','forbidden','notes','same','mismatch') {
        $published = $scenario -in 'notes','same','mismatch'
        $state = @{ Wait = 0; Tickets = 0; Puts = 0; Patches = 0; Reads = 0
            Release = @{ id = '1'; tag_name = 'v1.2.3'; prerelease = $false; draft = !$published
                assets = @($assets | Where-Object name -CEQ 'SHA256SUMS.txt'); body = '旧说明' } }
        if ($scenario -eq 'same') { $state.Release.body = '补充说明' }
        $failure = $null
        try { $null = & $sync -Tag v1.2.3 -GitHubRepository example/source -CnbRepository example/mirror }
        catch { $failure = $_.Exception.Message }
        $ok = switch ($scenario) {
            'timeout'     { !$failure -and $state.Puts -eq 2 -and $state.Tickets -eq 3 -and $state.Wait -eq 3 }
            'confirm'     { !$failure -and $state.Puts -eq 1 -and $state.Tickets -eq 2 -and $state.Wait -eq 3 }
            'unavailable' { $failure -like '*503*' -and $state.Puts -eq 3 -and $state.Wait -eq 9 }
            'forbidden'   { $failure -like '*403*' -and $state.Puts -eq 1 -and !$state.Wait }
            'notes'       { !$failure -and $state.Patches -eq 1 }
            'same'        { !$failure -and !$state.Patches }
            'mismatch'    { $failure -like '*与 GitHub 不同*' }
        }
        if (!$ok -or ($published -and $state.Tickets) -or ($failure -and $state.Patches) -or
            (!$failure -and ($state.Release.draft -or $state.Release.body -cne '补充说明' -or $state.Reads -ne 3))) {
            throw "同步验收失败（$scenario），原因 $failure，现场 $(ConvertTo-Json $state -Depth 5)"
        }
    }
    $env:CNB_TOKEN = $null
    foreach ($scenario in 'check-github','check-both','check-missing','check-incomplete','check-mismatch') {
        $state = @{ Pages = 0; Reads = 0 }
        $options = @{ Tag = 'v1.2.3'; GitHubRepository = 'example/source'; CheckOnly = $true }
        if ($scenario -ne 'check-github') { $options.CnbRepository = 'example/mirror' }
        $failure = $null
        try { $null = & $sync @options }
        catch { $failure = $_.Exception.Message }
        $ok = switch ($scenario) {
            'check-github'     { !$failure -and !$state.Pages -and !$state.Reads }
            'check-both'       { !$failure -and $state.Pages -eq 2 -and $state.Reads -eq 3 }
            'check-missing'    { $failure -like '*没有读到*' -and !$state.Reads }
            'check-incomplete' { $failure -like '*SHA256SUMS.sig*' -and !$state.Reads }
            'check-mismatch'   { $failure -like '*与 GitHub 不同*' -and $state.Reads -eq 1 }
        }
        if (!$ok) { throw "只读检查验收失败（$scenario），原因 $failure" }
    }
    Write-Output "$Product 的 CNB 同步和只读检查离线验收通过，12 个场景。"
} finally {
    $env:CNB_TOKEN = $previous
    $env:SIDESTAGE_GITHUB_READ_TOKEN = $readToken
}
