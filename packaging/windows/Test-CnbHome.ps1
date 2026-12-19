<#
.SYNOPSIS
    用本地 Git 仓库验收国内下载首页，不访问 GitHub、CNB，也不使用真实的发布令牌。
.DESCRIPTION
    验证首次创建、重复执行、新版本、补发旧版本和手工分支保护。测试现场保留在忽略提交的
    artifacts/checks/cnb-home 下，可检查源码树、提交父链和工作区未提交文件。
#>
#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Join-Path "$PSScriptRoot/../../artifacts/checks/cnb-home" ([guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Force -Path $root
$root = (Resolve-Path $root).Path
$origin = Join-Path $root 'origin'
$mirror = Join-Path $root 'mirror.git'
$runner = Join-Path $root 'runner'
$script = Join-Path $PSScriptRoot 'Sync-CnbHome.ps1'
$savedToken = $env:CNB_TOKEN
$savedProtocols = $env:GIT_ALLOW_PROTOCOL

function Invoke-RestMethod([uri] $Uri) {
    <# 旧正式版与新测试版使用不同名称，所有附件都在本机生成。 #>
    if ($Uri.AbsoluteUri -cnotmatch '^https://cnb.cool/example/mirror/-/releases/tags/(v[^/]+)$') { throw '意外的发行来源。' }
    $tagName = $Matches[1]
    $brand = if ($tagName -like 'v0.*' -or $tagName -eq 'v1.0.0-beta.2') { 'SideStage' } else { 'Sidetto' }
    @{ tag_name = $tagName; draft = $false; assets = @(@{ name = "$brand-$($tagName.Substring(1))-Setup-x64.exe"; size = 1024 }) }
}

function Invoke-TestSync([string] $Version) {
    <# 地址与真实发布调用同形；调用仓库的 Git 配置把二者改写为本地路径，协议白名单禁止回退联网。 #>
    & $script -Tag $Version -GitHubRepository 'example/source' -CnbRepository 'example/mirror'
}

function Get-TestMain {
    <# 读取目标仓库本身的分支，用于验证实际推送结果而不是本地生成的中间提交。 #>
    git -C $mirror rev-parse refs/heads/main
}

Push-Location $root
try {
    $env:CNB_TOKEN = 'offline-test'
    $env:GIT_ALLOW_PROTOCOL = 'file'
    git init -q -b main $origin
    git init -q --bare -b main $mirror
    git init -q -b main $runner
    git -C $origin config user.name Test
    git -C $origin config user.email test@example.invalid
    [IO.File]::WriteAllText((Join-Path $origin 'released.txt'), 'first')
    git -C $origin add released.txt
    git -C $origin commit -qm 'old'
    git -C $origin tag v1.0.0-beta.2
    git -C $origin tag v0.9.0
    git -C $origin tag v0.9.1
    $project = [IO.Directory]::CreateDirectory((Join-Path $origin 'src/SideStage.App'))
    [IO.File]::WriteAllText((Join-Path $project.FullName 'SideStage.App.csproj'),
        '<Project><PropertyGroup><Product>Sidetto</Product></PropertyGroup></Project>')
    git -C $origin add src/SideStage.App/SideStage.App.csproj
    git -C $origin commit -qm 'product renamed, installer unchanged'
    git -C $origin tag v0.9.2
    $null = [IO.Directory]::CreateDirectory((Join-Path $origin 'src/Sidetto.App'))
    git -C $origin mv src/SideStage.App/SideStage.App.csproj src/Sidetto.App/Sidetto.App.csproj
    git -C $origin commit -qm 'project renamed, installer unchanged'
    git -C $origin tag v0.9.3
    [IO.File]::WriteAllText((Join-Path $origin 'released.txt'), 'new')
    [IO.File]::WriteAllText((Join-Path $origin 'README.md'), "# SideStage`n`n原发行说明")
    git -C $origin add released.txt README.md
    git -C $origin commit -qm 'new'
    git -C $origin tag -a v1.0.0-beta.10 -m 'annotated'
    git -C $origin tag v1.0.0
    git -C $origin tag v1.1.0-beta.1
    Set-Location $runner
    # POSIX 路径用普通 [uri] 转换可能变成相对 URI；显式指定 file 协议，两个平台都不能访问外网。
    $from = [UriBuilder]::new('file','',-1,$origin.Replace('\','/')).Uri.AbsoluteUri
    $to = [UriBuilder]::new('file','',-1,$mirror.Replace('\','/')).Uri.AbsoluteUri
    git config "url.$from.insteadOf" 'https://github.com/example/source.git'
    git config "url.$to.insteadOf" 'https://cnb.cool/example/mirror.git'
    if ((git ls-remote --get-url 'https://github.com/example/source.git') -cne $from -or
        (git ls-remote --get-url 'https://cnb.cool/example/mirror.git') -cne $to) { throw '离线 Git 地址映射未生效。' }
    [IO.File]::WriteAllText((Join-Path $runner 'local-only.txt'), 'not public')
    git add local-only.txt
    $index = git write-tree

    Invoke-TestSync 'v1.0.0-beta.2'
    $first = Get-TestMain
    $readme = (git -C $mirror show 'main:README.md') -join "`n"
    if (!$readme.Contains('https://cnb.cool/example/mirror/-/releases/download/v1.0.0-beta.2/SideStage-1.0.0-beta.2-Setup-x64.exe')) { throw '缺少首版下载链接。' }
    Invoke-TestSync 'v1.0.0-beta.2'
    if ((Get-TestMain) -ne $first) { throw '重复运行产生多余提交。' }
    Invoke-TestSync 'v1.0.0-beta.10'
    $latest = Get-TestMain
    $commit = git -C $origin rev-parse 'v1.0.0-beta.10^{commit}'
    if ((git -C $mirror rev-parse 'main^1') -ne $first -or (git -C $mirror rev-parse 'main^2') -ne $commit) { throw '镜像或发行提交的父链不正确。' }
    if ((git -C $mirror diff --name-only $commit main) -cne 'README.md') { throw '镜像包含了发行源码以外的改动。' }
    if (((git -C $mirror show 'main:README.md') -join "`n") -notmatch '原发行说明') { throw '未保留发行版原有的 README。' }
    Invoke-TestSync 'v1.0.0-beta.2'
    if ((Get-TestMain) -ne $latest -or (git write-tree) -ne $index) { throw '旧版本回退了首页或改变了工作索引。' }
    # 在新测试版之后补发较低的正式版，两条下载线分别前进，首页源码始终对应主按钮。
    Invoke-TestSync 'v0.9.0'
    Invoke-TestSync 'v0.9.1'
    $readme = (git -C $mirror show 'main:README.md') -join "`n"
    if ($readme -notmatch '下载正式版（v0\.9\.1）.*试用测试版（v1\.0\.0-beta\.10）' -or
        (git -C $mirror show 'main:released.txt') -cne 'first') { throw '补发正式版后主入口、测试入口或源码不正确。' }
    if (!$readme.Contains('/v0.9.1/SideStage-0.9.1-Setup-x64.exe') -or
        !$readme.Contains('/v1.0.0-beta.10/Sidetto-1.0.0-beta.10-Setup-x64.exe')) { throw '两个渠道的文件名混用了。' }
    if (!$readme.StartsWith("# SideStage`n")) { throw '较新的测试版改变了正式版首页名称。' }
    Invoke-TestSync 'v0.9.2'
    $readme = (git -C $mirror show 'main:README.md') -join "`n"
    if (!$readme.StartsWith("# Sidetto`n") -or !$readme.Contains('/v0.9.2/SideStage-0.9.2-Setup-x64.exe')) {
        throw '过渡版首页应显示 Sidetto，下载地址沿用原附件名。'
    }
    Invoke-TestSync 'v0.9.3'
    $readme = (git -C $mirror show 'main:README.md') -join "`n"
    if (!$readme.StartsWith("# Sidetto`n") -or !$readme.Contains('/v0.9.3/SideStage-0.9.3-Setup-x64.exe')) {
        throw '项目目录更名后，首页仍应根据项目名称和实际附件生成。'
    }
    $stableTip = Get-TestMain
    Invoke-TestSync 'v1.0.0-beta.10'
    Invoke-TestSync 'v0.9.0'
    if ((Get-TestMain) -ne $stableTip) { throw '重新同步测试版或旧正式版改变了首页。' }
    Invoke-TestSync 'v1.0.0'
    $latest = Get-TestMain
    $readme = (git -C $mirror show 'main:README.md') -join "`n"
    if ($readme -notmatch '下载正式版（v1\.0\.0）' -or $readme.Contains('试用测试版')) { throw '正式发布后仍推荐旧的测试包。' }
    if (!$readme.StartsWith("# Sidetto`n") -or !$readme.Contains('/v1.0.0/Sidetto-1.0.0-Setup-x64.exe')) { throw '正式版名称没有随附件更新。' }
    Invoke-TestSync 'v1.0.0-beta.10'
    if ((Get-TestMain) -ne $latest) { throw '重复同步旧测试版不能重新展示它。' }
    Invoke-TestSync 'v1.1.0-beta.1'
    $latest = Get-TestMain
    $readme = (git -C $mirror show 'main:README.md') -join "`n"
    if ($readme -notmatch '下载正式版（v1\.0\.0）.*试用测试版（v1\.1\.0-beta\.1）') { throw '发布新一轮 Beta 后正式版仍应是首选下载。' }
    git -C $mirror -c user.name=Test -c user.email=test@example.invalid commit-tree 'main^{tree}' -p main -m 'manual' |
        ForEach-Object { git -C $mirror update-ref refs/heads/main $_ $latest }
    $manual = Get-TestMain
    try { Invoke-TestSync 'v1.0.0-beta.10'; throw '未拒绝覆盖手工分支。' }
    catch { if ($_.Exception.Message -notlike '*不是发布镜像维护的分支*') { throw } }
    if ((Get-TestMain) -ne $manual) { throw '手工分支被修改。' }
    Write-Output '镜像首页离线验收通过。'
} finally {
    Pop-Location
    $env:CNB_TOKEN = $savedToken
    $env:GIT_ALLOW_PROTOCOL = $savedProtocols
}
