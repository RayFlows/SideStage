<#
.SYNOPSIS
    离线检查公告和版本清单的生成、签名、版本范围和双源校验。
.DESCRIPTION
    使用一次性测试证书和临时发行目录。测试包只有几行文字，两个来源都从临时目录读取。
    脚本不会访问用户的证书库、正式发行文件或发布站点。
#>
#requires -Version 7.4
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$fixture = [IO.Directory]::CreateTempSubdirectory('Sidetto-FeedTest-')
$repository = $fixture.FullName
$rsa = [Security.Cryptography.RSA]::Create(2048)
$algorithm = [Security.Cryptography.HashAlgorithmName]::SHA256
$pss = [Security.Cryptography.RSASignaturePadding]::Pss
$request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=FeedTest', $rsa, $algorithm, $pss)
$temporaryCert = $request.CreateSelfSigned([DateTimeOffset]::Now.AddMinutes(-1), [DateTimeOffset]::Now.AddHours(1))
$generator = "$repository/packaging/feed/New-ProjectFeed.ps1"
$downloads = [Collections.Generic.List[string]]::new()
$mismatch = $false

function Get-Item([string] $LiteralPath) {
    # 仅替代生成脚本的测试证书项。安装包路径必须位于本次临时目录。
    if ($LiteralPath -ceq "Cert:\CurrentUser\My\$($temporaryCert.Thumbprint)") { return $temporaryCert }
    if (![IO.Path]::GetFullPath($LiteralPath).StartsWith("$repository\")) { throw '意外的本地路径。' }
    Microsoft.PowerShell.Management\Get-Item -LiteralPath $LiteralPath
}

function Invoke-WebRequest([uri] $Uri, $OutFile, $TimeoutSec, $OperationTimeoutSeconds) {
    # 只模拟发行附件的读取，按来源记下实际请求。最后一轮故意让国内源返回不同的内容。
    if ($Uri.AbsoluteUri -cnotmatch '\Ahttps://(github\.com/RayFlows/Sidetto|cnb\.cool/fouramstage/SideStage/-)/releases/download/v([0-9.a-z-]+)/([A-Za-z0-9.-]+)\z') {
        throw "意外的附件地址 $Uri"
    }
    $downloads.Add($Uri.AbsoluteUri)
    [IO.File]::Copy("$repository/artifacts/releases/$($Matches[2])/$($Matches[3])", $OutFile, $true)
    if ($mismatch -and $Uri.Host -eq 'cnb.cool') { [IO.File]::AppendAllText($OutFile, 'changed') }
}

function Read-VerifiedDocument([string] $Path) {
    $envelope = [IO.File]::ReadAllText($Path) | ConvertFrom-Json
    $payload = [Convert]::FromBase64String($envelope.payload)
    $signature = [Convert]::FromBase64String($envelope.signature)
    if (!$rsa.VerifyData($payload, $signature, $algorithm, $pss)) { throw '生成的文件验签失败。' }
    [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
}

function Assert-FeedRejected([hashtable] $Parameters, [string] $Reason) {
    try {
        & $generator @Parameters -OutputDirectory "$repository/rejected" -Thumbprint $temporaryCert.Thumbprint
    } catch {
        if (!$_.Exception.Message.Contains($Reason)) { throw }
        return
    }
    throw "校验未能拦下本次生成。预期原因 $Reason"
}

try {
    $null = [IO.Directory]::CreateDirectory("$repository/packaging/feed")
    $null = [IO.Directory]::CreateDirectory("$repository/docs/releases")
    Copy-Item -LiteralPath "$PSScriptRoot/New-ProjectFeed.ps1" -Destination $generator
    $options = @{ Thumbprint = $temporaryCert.Thumbprint; OutputDirectory = "$repository/result" }
    $null = & $generator @options -Kind notices -Title '本地测试' -Body "第一行`n第二行" `
        -MinVersion 0.3.0-beta.5 -MaxVersion 0.3.0 -Days 7
    $notice = Read-VerifiedDocument "$repository/result/notices.json"
    if ($notice.kind -cne 'sidetto/v1/notices' -or $notice.items.Count -ne 1 -or
        $notice.items[0].body -cne "第一行`n第二行" -or $notice.items[0].minVersion -cne '0.3.0-beta.5' -or
        $notice.items[0].maxVersion -cne '0.3.0' -or $notice.expires - $notice.issued -ne 7 * 86400) {
        throw '公告正文、版本范围或有效期与传入的值不同。'
    }
    Assert-FeedRejected @{ Kind='notices'; Title='测试'; Body='正文'; MinVersion='0.3.0'; MaxVersion='0.3.0-beta.5' } '起止版本'
    Assert-FeedRejected @{ Kind='notices'; Title='测试'; Body='正文'; MaxVersion='0.03.0' } '版本号无效'
    Assert-FeedRejected @{ Kind='notices'; Title='测试'; Body="正文`u{202e}" } '纯文本正文'
    Assert-FeedRejected @{ Kind='updates'; Version='1.0.0'; Empty=$true } '空清单'
    Write-Output '通过公告验签、版本范围、有效期与无效输入检查。'

    $versions = '0.3.0','0.3.1-beta.1'
    foreach ($number in $versions) {
        $folder = [IO.Directory]::CreateDirectory("$repository/artifacts/releases/$number").FullName
        $product = if ($number.Contains('-')) { 'Sidetto' } else { 'SideStage' }
        $installer = "$product-$number-Setup-x64.exe"
        [IO.File]::WriteAllText("$folder/$installer", 'offline fixture')
        $digest = (Get-FileHash -LiteralPath "$folder/$installer").Hash.ToLowerInvariant()
        $bytes = [Text.Encoding]::ASCII.GetBytes("$digest  $installer`r`n")
        [IO.File]::WriteAllBytes("$folder/SHA256SUMS.txt", $bytes)
        [IO.File]::WriteAllBytes("$folder/SHA256SUMS.sig", $rsa.SignData($bytes, $algorithm, $pss))
        [IO.File]::WriteAllText("$repository/docs/releases/v$number.md", '测试说明')
    }
    $null = & $generator @options -Kind updates -Version $versions -Github RayFlows/Sidetto
    $updates = Read-VerifiedDocument "$repository/result/updates.json"
    if ($updates.kind -cne 'sidetto/v1/updates' -or $updates.items.Count -ne 2 -or
        $updates.items[0].installer -cne 'SideStage-0.3.0-Setup-x64.exe' -or
        $updates.items[1].installer -cne 'Sidetto-0.3.1-beta.1-Setup-x64.exe' -or
        ($downloads | Sort-Object -Unique).Count -ne 12) { throw '版本清单或附件核对次数有误。' }
    $mismatch = $true
    Assert-FeedRejected @{ Kind='updates'; Version=$versions; Github='RayFlows/Sidetto' } '公开附件与本地发行文件不一致'
    Write-Output '通过正式版、测试版、新旧安装包名称和双源附件核对。'
} finally {
    $temporaryCert.Dispose()
    $rsa.Dispose()
    $parent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
    if ($fixture.Parent.FullName -eq $parent -and $fixture.Name.StartsWith('Sidetto-FeedTest-')) {
        Remove-Item -LiteralPath $fixture.FullName -Recurse -Force
    }
}
