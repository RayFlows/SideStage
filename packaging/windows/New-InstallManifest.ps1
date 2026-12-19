<#
.SYNOPSIS
    给这次打包的原始发布目录生成文件清单，和最终的安装包一起存档。
.DESCRIPTION
    只清点已经通过布局检查的程序、字体和授权文件。联网发行包使用更新证书签名，
    离线试装包只输出本地核对用的明文，避免误用正式证书。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Directory,
    [Parameter(Mandatory)][string] $Installer,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string] $BuildId,
    [Security.Cryptography.RSA] $Signer
)
$ErrorActionPreference = 'Stop'
$package = Get-Item -LiteralPath $Installer
if ($package.Name -cnotmatch '\A(?:SideStage|Sidetto)-(\d+\.\d+\.\d+(?:-(?:alpha|beta|rc)\.\d+)?)-Setup-x64\.exe\z') {
    throw '请检查安装包文件名。'
}
$version = $Matches[1]
$root = (Get-Item -LiteralPath $Directory).FullName
$null = & "$PSScriptRoot/Test-PublishLayout.ps1" -Directory $root
$files = @(foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File -Force | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath($root, $file.FullName).Replace('\','/')
    [ordered]@{
        path = $relative
        size = $file.Length
        sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
})
$manifest = [ordered]@{
    kind = 'sidetto/v2/manifest'
    version = $version
    architecture = 'win-x64'
    build = $BuildId
    installer = $package.Name
    size = $package.Length
    sha256 = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    files = $files
}
$json = ConvertTo-Json -InputObject $manifest -Depth 5 -Compress
$name = 'install-manifest.unsigned.json'
if ($Signer) {
    if ($Signer.KeySize -lt 2048) { throw '更新签名需要至少 2048 位的 RSA 证书。' }
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $signature = $Signer.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pss)
    $json = ConvertTo-Json -Compress -InputObject @{
        payload = [Convert]::ToBase64String($bytes)
        signature = [Convert]::ToBase64String($signature)
    }
    $name = 'install-manifest.json'
}
if ([Text.Encoding]::UTF8.GetByteCount($json) -gt 128KB) { throw '安装文件清单超出站点的大小限制。' }
[IO.File]::WriteAllText((Join-Path $package.DirectoryName $name), $json, [Text.UTF8Encoding]::new($false))
Write-Output "已记录 $($files.Count) 个安装文件，清单保存在安装包旁的 $name。"
