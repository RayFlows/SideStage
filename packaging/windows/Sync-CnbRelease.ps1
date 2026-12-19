<#
.SYNOPSIS
    将 GitHub 已发布的安装包原样同步到维护者指定的 CNB 公开仓库。
.DESCRIPTION
    使用 PowerShell 7。先校验 GitHub 附件，再非强制推送单个标签，上传到草稿并发布。
    中断后可以重跑。已公开的版本核对文件后只更新发行说明。写入令牌仅来自 CNB_TOKEN 环境变量。
.PARAMETER CheckOnly
    下载并校验 GitHub 公开附件。指定 CnbRepository 时，同时从该地址匿名检查发行列表和附件。
    不需要 CNB 账号，不更改任何远端或本地 Git 引用。
    本地默认匿名读取元数据；CI 可使用只读令牌查询，附件下载仍走用户的匿名入口。
#>
#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\Av?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(alpha|beta|rc)\.(0|[1-9]\d*))?\z')][string] $Tag,
    [ValidatePattern('\A[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9][A-Za-z0-9_.-]*\z')][string] $GitHubRepository = 'RayFlows/SideStage',
    [ValidateLength(3,255)][ValidatePattern('\A(?:[A-Za-z0-9][A-Za-z0-9_.-]*/)+[A-Za-z0-9][A-Za-z0-9_.-]*\z')][string] $CnbRepository,
    [switch] $CheckOnly
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = $Tag -creplace '^v', ''
$files = @()
$headers = @{ Accept = 'application/json'; 'User-Agent' = 'SideStage-ReleaseMirror' }
$stage = Join-Path ([IO.Path]::GetTempPath()) ("sidestage-cnb-" + [guid]::NewGuid().ToString('N'))

function Invoke-ReleaseTransfer([string] $Label, [scriptblock] $Transfer) {
    <# 临时网络错误最多重试两次。只记录操作名和状态码，避免输出带签名的上传地址。 #>
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try { return & $Transfer $attempt }
        catch {
            $errorInfo = $_.Exception
            $code = [int]($errorInfo.Response.StatusCode ?? $errorInfo.StatusCode)
            $transient = $code -in 408, 429 -or ($code -ge 500 -and $code -lt 600) -or
                ($code -eq 0 -and ($errorInfo -is [Net.Http.HttpRequestException] -or
                    $errorInfo -is [Net.Http.HttpIOException] -or $errorInfo -is [OperationCanceledException] -or
                    $errorInfo -is [TimeoutException] -or $errorInfo -is [Net.WebException]))
            $reason = if ($code) { "HTTP $code" } else { $errorInfo.GetType().Name }
            if (!$transient -or $attempt -eq 3) { throw "$Label 失败（$reason，第 $attempt 次）。" }
            Write-Warning "$Label 遇到 $reason，稍后重试。"
            Start-Sleep -Seconds (3 * $attempt)
        }
    }
}

function Invoke-CnbApi([string] $Method, [uri] $Uri, [hashtable] $Body, [switch] $AllowMissing) {
    <# 仅对固定仓库的 CNB API 发送令牌，拒绝跨域跳转。404 仅在查询可不存在的发行版时放行。 #>
    if ($Uri.GetLeftPart([UriPartial]::Authority) -cne 'https://api.cnb.cool' -or
        !$Uri.AbsolutePath.StartsWith("/$CnbRepository/-/releases", [StringComparison]::Ordinal)) { throw '拒绝向非发行 API 发送凭证。' }
    $options = @{ Method = $Method; Uri = $Uri; Headers = @{ Authorization = "Bearer $env:CNB_TOKEN"; Accept = 'application/json' }
        MaximumRedirection = 0; SkipHttpErrorCheck = $true; TimeoutSec = 30; OperationTimeoutSeconds = 30 }
    if ($Body) { $options.ContentType = 'application/json'; $options.Body = ConvertTo-Json -InputObject $Body -Compress }
    $result = Invoke-WebRequest @options
    if ($AllowMissing -and $result.StatusCode -eq 404) { return }
    if ($result.StatusCode -notin (200..299)) {
        throw [Net.Http.HttpRequestException]::new("CNB 发行 API 返回 HTTP $($result.StatusCode)。", $null, $result.StatusCode)
    }
    if ($result.Content -and $result.Headers['Content-Type'] -match 'json') { $result.Content | ConvertFrom-Json }
}

function Assert-PublicListing([string] $Root) {
    <# 旧客户端检查版本时不跟随重定向。按相同的分页方式读取公开列表，附件另走下载入口。 #>
    for ($page = 1; $page -le 20; $page++) {
        $entries = Invoke-RestMethod -Uri "${Root}?page_size=50&page=$page" -Headers $headers `
            -MaximumRedirection 0 -TimeoutSec 30 -OperationTimeoutSeconds 30
        $matchesForTag = @($entries | Where-Object { $_.tag_name -ceq $Tag })
        if ($matchesForTag.Count) {
            $entry = $matchesForTag[0]
            if ($matchesForTag.Count -ne 1 -or $entry.draft -ne $false -or $entry.prerelease -ne $gh.prerelease -or
                (& "$PSScriptRoot/Get-ReleaseInstaller.ps1" -Release $entry -Tag $Tag) -cne $installer) {
                throw "CNB 公开列表中的 $Tag 与 GitHub 不一致。"
            }
            foreach ($name in $files) {
                $asset = @($entry.assets | Where-Object { $_.name -ceq $name })
                $original = $gh.assets | Where-Object { $_.name -ceq $name }
                if ($asset.Count -ne 1 -or $asset[0].size -ne $original.size -or
                    ($asset[0].hash_algo -ceq 'sha256' -and "sha256:$($asset[0].hash_value)" -ine $original.digest)) {
                    throw "CNB 公开列表中的 $name 与 GitHub 不一致。"
                }
            }
            return
        }
        if ($entries.Count -lt 50) { break }
    }
    throw "在 CNB 公开列表中没有读到 $Tag。"
}

function Assert-PublicCopy([string] $Root) {
    <# 从用户实际使用的公开入口回读每个附件并核对摘要，未免登录开放的镜像不会通过。 #>
    foreach ($file in $files) {
        $copy = Join-Path $stage 'public-copy'
        Invoke-ReleaseTransfer "回读 CNB 的 $file" {
            Invoke-WebRequest -Uri "$Root/download/$Tag/$file" -OutFile $copy -TimeoutSec 30 -OperationTimeoutSeconds 60
        }
        if ((Get-FileHash -LiteralPath $copy).Hash -cne (Get-FileHash -LiteralPath (Join-Path $stage $file)).Hash) {
            throw "CNB 的 $file 与 GitHub 不同；不会覆盖已发布版本。"
        }
    }
}

function Send-DraftAsset([IO.FileInfo] $FileInfo, [string] $ReleaseId) {
    <# 确认请求丢失时，附件可能已经写入草稿。先回读再申请新地址，遇到发布状态变化就停止。 #>
    $name = $FileInfo.Name
    $digest = (Get-FileHash -LiteralPath $FileInfo.FullName).Hash
    Invoke-ReleaseTransfer "上传 CNB 的 $name" {
        $draft = Invoke-CnbApi GET "$api/tags/$Tag"
        if ($draft.draft -ne $true -or $draft.tag_name -cne $Tag -or [string]$draft.id -cne $ReleaseId) {
            throw '发行草稿已变化。'
        }
        $existing = @($draft.assets | Where-Object { $_.name -ceq $name })
        if ($existing.Count -eq 1 -and $existing[0].size -eq $FileInfo.Length -and
            $existing[0].hash_algo -eq 'sha256' -and $existing[0].hash_value -eq $digest) { return }
        $ticket = Invoke-CnbApi POST "$api/$ReleaseId/asset-upload-url" @{ asset_name = $name; size = $FileInfo.Length; overwrite = $true; ttl = 0 }
        $upload = [uri]$ticket.upload_url
        if (!$upload.IsAbsoluteUri -or $upload.Scheme -cne 'https' -or !$ticket.verify_url) { throw 'CNB 返回的上传信息不完整。' }
        $null = Invoke-WebRequest -Method Put -Uri $upload -InFile $FileInfo.FullName -ContentType 'application/octet-stream' `
            -MaximumRedirection 0 -TimeoutSec 180 -OperationTimeoutSeconds 60
        $confirm = [uri]::new([uri]'https://api.cnb.cool/', [string]$ticket.verify_url)
        $null = Invoke-CnbApi POST $confirm
    }
}

if (!$CheckOnly -and (!$CnbRepository -or !$env:CNB_TOKEN)) { throw '发布需要明确的 CNB 仓库和 CNB_TOKEN；仅检查时使用 -CheckOnly。' }
$null = New-Item -ItemType Directory -Path $stage
try {
    # GitHub 令牌仅用于固定 API 上的发行元数据，不能跟随重定向或传给附件 CDN、CNB。
    $metadata = @{ Headers = $headers; TimeoutSec = 30; OperationTimeoutSeconds = 30; MaximumRedirection = 0 }
    if ($env:SIDESTAGE_GITHUB_READ_TOKEN) {
        $metadata.Authentication = 'Bearer'
        $metadata.Token = ConvertTo-SecureString $env:SIDESTAGE_GITHUB_READ_TOKEN -AsPlainText -Force
    }
    $gh = Invoke-ReleaseTransfer '读取 GitHub 发行记录' {
        Invoke-RestMethod -Uri "https://api.github.com/repos/$GitHubRepository/releases/tags/$Tag" @metadata
    }
    if ($gh.tag_name -cne $Tag -or $gh.draft -ne $false -or ($version.Contains('-') -and !$gh.prerelease)) { throw 'GitHub 标签、草稿状态或测试渠道不符合发行约定。' }
    $installer = & "$PSScriptRoot/Get-ReleaseInstaller.ps1" -Release $gh -Tag $Tag
    $files = @('SHA256SUMS.txt', $installer)
    # 保留历史版本的双附件格式。新版本签名与正文一样从 GitHub 校验后原样镜像。
    if ($gh.assets.name -ccontains 'SHA256SUMS.sig') { $files += 'SHA256SUMS.sig' }
    elseif ($version -cnotin @('0.1.0-beta.1','0.1.0-beta.2','0.1.0-beta.3','0.1.0-beta.4')) {
        throw '新发行版缺少 SHA256SUMS.sig，不能同步为可更新版本。'
    }
    foreach ($file in $files) {
        $asset = @($gh.assets | Where-Object { $_.name -ceq $file -and $_.state -ceq 'uploaded' })
        if ($asset.Count -ne 1 -or $asset[0].size -le 0) { throw "GitHub 尚无完整的 $file。" }
        $path = Join-Path $stage $file
        Invoke-ReleaseTransfer "下载 GitHub 的 $file" {
            Invoke-WebRequest -Uri "https://github.com/$GitHubRepository/releases/download/$Tag/$file" -OutFile $path -TimeoutSec 30 -OperationTimeoutSeconds 60
        }
        $hash = (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()
        if ("sha256:$hash" -cne $asset[0].digest) { throw "GitHub 附件 $file 的 SHA-256 不匹配。" }
    }
    $sums = (Get-Content -LiteralPath (Join-Path $stage $files[0]) -Raw).TrimEnd("`r","`n")
    $installerHash = (Get-FileHash -LiteralPath (Join-Path $stage $installer)).Hash.ToLowerInvariant()
    if ($sums -cne "$installerHash  $installer") { throw '安装包与 SHA256SUMS.txt 不匹配。' }
    $public = "https://cnb.cool/$CnbRepository/-/releases"
    if ($CheckOnly) {
        if ($CnbRepository) {
            Assert-PublicListing $public
            Assert-PublicCopy $public
            Write-Output "$Tag 在 $CnbRepository 的公开列表和下载附件与 GitHub 一致。"
        } else { Write-Output "$Tag 的 GitHub 发行附件校验通过。" }
        return
    }

    $api = "https://api.cnb.cool/$CnbRepository/-/releases"
    $release = Invoke-ReleaseTransfer '读取 CNB 发行记录' { Invoke-CnbApi GET "$api/tags/$Tag" -AllowMissing }
    if ($release -and ($release.tag_name -cne $Tag -or $release.id -notmatch '\A[0-9]+\z')) { throw 'CNB 的发行记录与标签不符。' }
    if ($release -and !$release.draft) {
        if ($release.prerelease -ne $gh.prerelease) { throw '已公开镜像的发行渠道与 GitHub 不一致。' }
        Assert-PublicCopy $public
        if (([string]$release.body).Replace("`r`n","`n") -cne ([string]$gh.body).Replace("`r`n","`n")) {
            $null = Invoke-ReleaseTransfer '同步 CNB 发行说明' {
                Invoke-CnbApi PATCH "$api/$($release.id)" @{ body = [string]$gh.body }
            }
            Write-Output "$Tag 已同步发行说明，保留原有附件。"
            return
        }
        Write-Output "$Tag 已同步，无需重复发布。"
        return
    }

    # 从实际 GitHub 源取标签，不信任同名本地引用；只推该标签，从不强推或改动 CNB 默认分支。
    $ref = "refs/tags/$Tag"
    git fetch --no-tags "https://github.com/$GitHubRepository.git" "${ref}:${ref}"
    $commit = git rev-parse --verify "${ref}^{commit}"
    $basic = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("cnb:$env:CNB_TOKEN"))
    $env:SIDESTAGE_CNB_GIT_HEADER = "Authorization: Basic $basic"
    try { git --config-env=http.https://cnb.cool/.extraHeader=SIDESTAGE_CNB_GIT_HEADER -c http.followRedirects=false push "https://cnb.cool/$CnbRepository.git" "${ref}:${ref}" }
    finally { Remove-Item Env:SIDESTAGE_CNB_GIT_HEADER }

    if (!$release) {
        $release = Invoke-CnbApi POST $api @{ tag_name = $Tag; target_commitish = $commit; name = $gh.name
            body = $gh.body; draft = $true; prerelease = [bool]$gh.prerelease }
    }
    if ($release.draft -ne $true -or $release.tag_name -cne $Tag -or $release.id -notmatch '\A[0-9]+\z') { throw '未取得对应标签的发行草稿。' }
    foreach ($file in $files) {
        Send-DraftAsset (Get-Item -LiteralPath (Join-Path $stage $file)) $release.id
    }
    $null = Invoke-ReleaseTransfer '发布 CNB 草稿' {
        Invoke-CnbApi PATCH "$api/$($release.id)" @{ draft = $false; prerelease = [bool]$gh.prerelease; body = [string]$gh.body }
    }
    Assert-PublicCopy $public
    Write-Output "已校验国内公开下载：$public/tag/$Tag"
} finally {
    # 仅清理本次创建的几个固定文件，不递归操作临时目录。
    foreach ($file in @($files) + 'public-copy') { Remove-Item -LiteralPath (Join-Path $stage $file) -ErrorAction SilentlyContinue }
    [IO.Directory]::Delete($stage)
}
