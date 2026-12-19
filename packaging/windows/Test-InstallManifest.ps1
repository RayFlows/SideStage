<#
.SYNOPSIS
    从本机可信的安装包解出实际负载，和构建时记录的文件清单逐项比对。
.DESCRIPTION
    不运行安装包。离线试装用明文清单，联网发行需要显式提供更新公钥 public.pem。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Installer,
    [Parameter(Mandatory)][string] $Unpacker,
    [string] $PublicKey
)
$ErrorActionPreference = 'Stop'
$package = Get-Item -LiteralPath $Installer
$folder = $package.DirectoryName
if ($PublicKey) {
    $envelope = [IO.File]::ReadAllText("$folder/install-manifest.json") | ConvertFrom-Json
    $payload = [Convert]::FromBase64String($envelope.payload)
    $key = [Security.Cryptography.RSA]::Create()
    try {
        $key.ImportFromPem([IO.File]::ReadAllText($PublicKey))
        if ($key.KeySize -lt 2048 -or !$key.VerifyData($payload, [Convert]::FromBase64String($envelope.signature),
            [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)) {
            throw '安装文件清单签名不匹配。'
        }
    } finally { $key.Dispose() }
    $manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
} else {
    if (Test-Path -LiteralPath "$folder/install-manifest.json") { throw '请用 -PublicKey 指定可信发行公钥。' }
    $manifest = [IO.File]::ReadAllText("$folder/install-manifest.unsigned.json") | ConvertFrom-Json
}
if ($manifest.kind -cne 'sidetto/v2/manifest' -or $manifest.architecture -cne 'win-x64' -or
    $manifest.installer -cne $package.Name -or $manifest.size -ne $package.Length -or
    $manifest.sha256 -ne (Get-FileHash -LiteralPath $package.FullName).Hash) { throw '清单与安装包不匹配。' }

$scratch = [IO.Directory]::CreateTempSubdirectory('Sidetto-Manifest-')
try {
    $wizard = Join-Path $scratch.FullName 'wizard.exe'
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($package.FullName))
    $inner = $assembly.GetManifestResourceStream('SideStage.InnoSetup')
    if (!$inner) { throw '安装包缺少 Inno 负载。' }
    try {
        $output = [IO.File]::Open($wizard, [IO.FileMode]::CreateNew)
        try { $inner.CopyTo($output) } finally { $output.Dispose() }
    } finally { $inner.Dispose() }
    & $Unpacker -x -q -b "-d$($scratch.FullName)" $wizard '{app}\*' | Out-Null
    if ($LASTEXITCODE) { throw '无法解出安装文件。' }
    $app = Join-Path $scratch.FullName '{app}'
    & "$PSScriptRoot/Test-PublishLayout.ps1" -Directory $app
    $version = (Get-Item -LiteralPath "$app/SideStage.exe").VersionInfo.ProductVersion.Split('+')[0]
    $files = @(Get-ChildItem -LiteralPath $app -File -Recurse -Force)
    if ($manifest.version -cne $version -or $manifest.files.Count -ne $files.Count) { throw '版本或文件总数不匹配。' }
    foreach ($file in $files) {
        $path = [IO.Path]::GetRelativePath($app, $file.FullName).Replace('\','/')
        $entry = @($manifest.files | Where-Object path -CEQ $path)
        if ($entry.Count -ne 1 -or $entry[0].size -ne $file.Length -or
            $entry[0].sha256 -ne (Get-FileHash -LiteralPath $file.FullName).Hash) { throw "安装文件与清单不符 $path" }
    }
    Write-Output "已核对 $version 安装包及 $($files.Count) 个实际安装文件。"
} finally {
    $parent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
    if ($scratch.Parent.FullName -eq $parent -and $scratch.Name.StartsWith('Sidetto-Manifest-')) {
        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    }
}
