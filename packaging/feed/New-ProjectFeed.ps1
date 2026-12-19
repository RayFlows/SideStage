<#
.SYNOPSIS
    在维护者的 Windows 电脑上生成 Sidetto 公告、版本清单或兼容规则，签名后输出到独立目录。
.DESCRIPTION
    使用与安装包相同的 Windows 证书。第一次部署或撤回时显式指定 -Empty。
    发版时分别回读两个公开源的安装包、摘要和签名。任何一项不一致都会终止本次生成。
    本脚本不登录服务器，不上传文件，不导出私钥。
#>
#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('notices','updates','compatibility')][string] $Kind,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [ValidatePattern('^[A-Fa-f0-9]{40}$')][string] $Thumbprint = $env:SIDESTAGE_UPDATE_SIGNER,
    [ValidateRange(1,90)][int] $Days = 30,
    [switch] $Empty,
    [string] $Title, [string] $Body, [string] $MinVersion, [string] $MaxVersion,
    [string[]] $Version,
    [hashtable[]] $Rules,
    [ValidatePattern('\A(?-i:RayFlows)/[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z')][string] $Github = 'RayFlows/SideStage',
    [ValidatePattern('\A(?-i:fouramstage)/[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z')][string] $Cnb = 'fouramstage/SideStage'
)
$ErrorActionPreference = 'Stop'
$Kind = $Kind.ToLowerInvariant()
if (!$Thumbprint) { throw '请选择用于安装包签名的证书。' }
$cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
if (!$cert.HasPrivateKey -or $cert.NotAfter -le [DateTime]::Now) { throw '签名证书不可用。' }
$key = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
$hash = [Security.Cryptography.HashAlgorithmName]::SHA256
$padding = [Security.Cryptography.RSASignaturePadding]::Pss
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")

function Assert-ProjectVersion([string] $Value) {
    if ($Value -cnotmatch '\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(alpha|beta|rc)\.(0|[1-9][0-9]*))?\z' -or
        [long]$Matches[1] -gt 65535 -or [long]$Matches[2] -gt 65535 -or [long]$Matches[3] -gt 65535 -or
        [long]$Matches[6] -gt [int]::MaxValue) { throw "版本号无效 $Value" }
}

function Get-VerifiedRelease([string] $Value, [switch] $Mapped) {
    # 选用本地签名过的安装包。远端元数据不能单独决定文件名或摘要。
    Assert-ProjectVersion $Value
    $directory = Join-Path $root "artifacts/releases/$Value"
    $sums = [IO.File]::ReadAllBytes("$directory/SHA256SUMS.txt")
    $sig = [IO.File]::ReadAllBytes("$directory/SHA256SUMS.sig")
    $prefix = if ($Mapped) { '[A-Za-z][A-Za-z0-9_-]{0,47}' } else { '(?:SideStage|Sidetto)' }
    if (!$key.VerifyData($sums, $sig, $hash, $padding) -or
        [Text.Encoding]::ASCII.GetString($sums) -cnotmatch "\A([a-f0-9]{64})  ($prefix-$([regex]::Escape($Value))-Setup-x64\.exe)(?:\r?\n)?\z") {
        throw "本地发行签名或文件名无效 $Value"
    }
    $digest = $Matches[1]
    $file = $Matches[2]
    $package = Get-Item -LiteralPath "$directory/$file"
    if ($package.Length -gt 300MB -or (Get-FileHash -LiteralPath $package.FullName).Hash -ne $digest) {
        throw "本地安装包校验失败 $Value"
    }
    $notes = [IO.File]::ReadAllText("$root/docs/releases/v$Value.md").Trim()
    if (!$notes -or $notes.Length -gt 16000 -or $notes -match '[\x00-\x09\x0b\x0c\x0e-\x1f\x7f-\x9f\u202a-\u202e\u2066-\u2069]') {
        throw '请检查发行说明的长度和控制字符。'
    }
    $scratch = [IO.Directory]::CreateTempSubdirectory('Sidetto-Verify-')
    $sample = Join-Path $scratch.FullName 'asset'
    try {
        foreach ($url in "https://github.com/$Github/releases/download/v$Value","https://cnb.cool/$Cnb/-/releases/download/v$Value") {
            foreach ($asset in 'SHA256SUMS.txt','SHA256SUMS.sig',$file) {
                Invoke-WebRequest -Uri "$url/$asset" -OutFile $sample -TimeoutSec 30 -OperationTimeoutSeconds 60
                if ((Get-FileHash -LiteralPath $sample).Hash -cne (Get-FileHash -LiteralPath "$directory/$asset").Hash) {
                    throw "公开附件与本地发行文件不一致 $asset"
                }
            }
        }
    } finally {
        [IO.File]::Delete($sample)
        $scratch.Delete()
    }
    return @{ version=$Value; installer=$file; sha256=$digest; size=$package.Length; notes=$notes; github=$Github; cnb=$Cnb }
}

# 同一渠道的区间包含两个端点。先检查所有规则，再下载各过渡版本的附件，每版只核对一次。
function Get-CompatibilityRules {
    if (!$Rules -or $Rules.Count -gt 16) { throw '请指定 1 到 16 条兼容规则。' }
    $ranges = @()
    $blocked = @()
    foreach ($rule in $Rules) {
        if (!$rule -or @($rule.Values | Where-Object { $_ -isnot [string] }).Count) { throw '规则字段请使用字符串。' }
        if ($rule.action -ceq 'block') {
            if ($rule.Count -ne 2) { throw '暂停单个版本只需要 action 和 version。' }
            Assert-ProjectVersion $rule.version
            if ($rule.version -in $blocked) { throw '请勿重复暂停同一个版本。' }
            $blocked += $rule.version
            continue
        }
        $mapped = $rule.ContainsKey('entry')
        if ($mapped -and ($rule.action -cne 'route' -or $rule.entry -cnotin 'SideStage.exe','Sidetto.exe')) {
            throw '请检查过渡版本的重启入口。'
        }
        if ($rule.action -cnotin 'pause','route' -or $rule.channel -cnotin 'all','preview','stable' -or
            $rule.Count -ne (4 + [int]($rule.action -ceq 'route') + [int]$mapped)) { throw '请检查兼容规则的操作、渠道和字段。' }
        Assert-ProjectVersion $rule.minVersion
        Assert-ProjectVersion $rule.maxVersion
        if ([semver]$rule.minVersion -gt [semver]$rule.maxVersion) { throw '起止版本顺序有误。' }
        foreach ($previous in $ranges) {
            if (($previous.channel -eq 'all' -or $rule.channel -eq 'all' -or $previous.channel -eq $rule.channel) -and
                [semver]$rule.minVersion -le [semver]$previous.maxVersion -and
                [semver]$rule.maxVersion -ge [semver]$previous.minVersion) { throw '同一渠道的版本范围有重叠。' }
        }
        if ($rule.action -ceq 'route') {
            Assert-ProjectVersion $rule.target
            if ([semver]$rule.target -le [semver]$rule.maxVersion -or
                ($rule.channel -cne 'preview' -and $rule.target.Contains('-'))) { throw '过渡版本需高于适用范围，且符合订阅渠道。' }
        }
        $ranges += $rule
    }
    $verified = @{}
    foreach ($versionNumber in $blocked) { @{ action='block'; version=$versionNumber } }
    foreach ($rule in $ranges) {
        $item = @{ action=$rule.action; channel=$rule.channel; minVersion=$rule.minVersion; maxVersion=$rule.maxVersion }
        if ($rule.action -ceq 'route') {
            if ($rule.target -in $blocked) { throw '过渡版本已暂停。' }
            $mapped = $rule.ContainsKey('entry')
            if ($mapped) { $item.entry = $rule.entry }
            $id = "$($rule.target)/$mapped"
            if (!$verified.ContainsKey($id)) { $verified[$id] = Get-VerifiedRelease $rule.target -Mapped:$mapped }
            $item.release = $verified[$id]
        }
        $item
    }
}

try {
    if (!$key -or $key.KeySize -lt 2048) { throw '签名需要至少 2048 位的 RSA 证书。' }
    if ($Rules -and $Kind -ne 'compatibility') { throw '只有兼容清单可以指定规则。' }
    $items = @()
    if ($Empty) {
        if ($Title -or $Body -or $Version -or $MinVersion -or $MaxVersion -or $Rules) { throw '空清单不能携带公告、版本或兼容规则。' }
    } elseif ($Kind -eq 'compatibility') {
        if ($Title -or $Body -or $Version -or $MinVersion -or $MaxVersion) { throw '请用 Rules 指定版本范围。' }
        $items = @(Get-CompatibilityRules)
    } elseif ($Kind -eq 'notices') {
        if ($Version -or [string]::IsNullOrWhiteSpace($Title) -or [string]::IsNullOrWhiteSpace($Body) -or
            $Title.Length -gt 36 -or $Body.Length -gt 2000 -or $Title -match '\p{Cc}' -or
            ($Title + $Body) -match '[\x00-\x09\x0b\x0c\x0e-\x1f\x7f-\x9f\u202a-\u202e\u2066-\u2069]') {
            throw '请填写公告标题（最多 36 字）和纯文本正文（最多 2000 字）。'
        }
        $notice = @{ title=$Title; body=$Body }
        if ($MinVersion) { Assert-ProjectVersion $MinVersion; $notice.minVersion = $MinVersion }
        if ($MaxVersion) { Assert-ProjectVersion $MaxVersion; $notice.maxVersion = $MaxVersion }
        if ($MinVersion -and $MaxVersion -and [semver]$MinVersion -gt [semver]$MaxVersion) { throw '起止版本顺序有误。' }
        $items += $notice
    } else {
        if ($Title -or $Body -or $MinVersion -or $MaxVersion -or !$Version -or $Version.Count -gt 2) {
            throw '请指定要发布的正式版或测试版。'
        }
        foreach ($value in $Version) { $items += Get-VerifiedRelease $value }
    }
    $issued = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $protocol = if ($Kind -eq 'compatibility') { 'v2' } else { 'v1' }
    $document = @{ kind="sidetto/$protocol/$Kind"; issued=$issued; expires=$issued + 86400 * $Days; items=$items }
    $data = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $document -Depth 6 -Compress))
    $signature = $key.SignData($data, $hash, $padding)
    $envelope = @{ payload=[Convert]::ToBase64String($data); signature=[Convert]::ToBase64String($signature) }
    $json = ConvertTo-Json -InputObject $envelope -Compress
    if ($json.Length -gt 128KB) { throw '签名结果超过客户端的大小限制。' }
    $output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
    $pem = Join-Path $output 'public.pem'
    if ((Test-Path -LiteralPath $pem) -and [IO.File]::ReadAllText($pem) -cne $key.ExportSubjectPublicKeyInfoPem()) {
        throw '该目录已经使用另一把签名密钥。'
    }
    [IO.File]::WriteAllText($pem, $key.ExportSubjectPublicKeyInfoPem())
    $path = Join-Path $output "$Kind.json"
    $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
    try { $stream.Write([Text.Encoding]::UTF8.GetBytes($json)) } finally { $stream.Dispose() }
    Get-FileHash -LiteralPath $path
} finally { if ($key) { $key.Dispose() } }
