<#
.SYNOPSIS
    离线检查公告、版本清单、兼容规则和安装文件清单的签名及内容。
.DESCRIPTION
    使用一次性测试证书和临时发行目录。测试包只有几行文字，两个来源都从临时目录读取。
    脚本不会访问用户的证书库、正式发行文件或发布站点。
#>
#requires -Version 7.4
[CmdletBinding()]
param([string] $ExportFixtures)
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
    if ($Uri.AbsoluteUri -cnotmatch '\Ahttps://(github\.com/RayFlows/(?:SideStage|Sidetto)|cnb\.cool/fouramstage/(?:SideStage|Sidetto)/-)/releases/download/v([0-9.a-z-]+)/([A-Za-z0-9.-]+)\z') {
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
    foreach ($github in 'RayFlows/SideStage','RayFlows/Sidetto') {
        foreach ($cnb in 'fouramstage/SideStage','fouramstage/Sidetto') {
            $downloads.Clear()
            $output = "$repository/result/$github/$cnb"
            $null = & $generator -OutputDirectory $output -Thumbprint $temporaryCert.Thumbprint `
                -Kind updates -Version $versions -Github $github -Cnb $cnb
            $updates = Read-VerifiedDocument "$output/updates.json"
            if ($updates.kind -cne 'sidetto/v1/updates' -or $updates.items.Count -ne 2 -or
                $updates.items[0].installer -cne 'SideStage-0.3.0-Setup-x64.exe' -or
                $updates.items[1].installer -cne 'Sidetto-0.3.1-beta.1-Setup-x64.exe' -or
                ($downloads | Sort-Object -Unique).Count -ne 12) { throw '版本清单或附件核对次数有误。' }
            foreach ($item in $updates.items) {
                if ($item.github -cne $github -or $item.cnb -cne $cnb) { throw '签名清单里的仓库名与指定的来源不同。' }
                foreach ($base in "https://github.com/$github","https://cnb.cool/$cnb/-") {
                    foreach ($asset in 'SHA256SUMS.txt','SHA256SUMS.sig',$item.installer) {
                        if ($downloads -cnotcontains "$base/releases/download/v$($item.version)/$asset") {
                            throw "没有核对 $base 上的 $asset。"
                        }
                    }
                }
            }
        }
    }
    $downloads.Clear()
    $route = @{ action='route'; minVersion='0.2.0'; maxVersion='0.3.0-beta.10'; channel='stable'; target='0.3.0'; entry='Sidetto.exe' }
    $pause = @{ action='pause'; minVersion='0.3.0-beta.2'; maxVersion='0.3.0-beta.10'; channel='preview' }
    $block = @{ action='block'; version='0.4.0' }
    $null = & $generator @options -Kind compatibility -Rules $route,$pause,$block -Github RayFlows/Sidetto
    $policy = Read-VerifiedDocument "$repository/result/compatibility.json"
    $next = $policy.items | Where-Object action -CEQ 'route'
    if ($policy.kind -cne 'sidetto/v2/compatibility' -or $policy.items.Count -ne 3 -or
        $next.release.installer -cne 'SideStage-0.3.0-Setup-x64.exe' -or $next.release.github -cne 'RayFlows/Sidetto' -or
        $next.entry -cne 'Sidetto.exe' -or $next.maxVersion -cne '0.3.0-beta.10' -or $downloads.Count -ne 6) {
        throw '过渡版本清单内容或双源检查有误。'
    }
    Assert-FeedRejected @{ Kind='compatibility'; Rules=@($route,$route) } '范围有重叠'
    Assert-FeedRejected @{ Kind='compatibility'; Rules=@($route,@{ action='block'; version='0.3.0' }) } '已暂停'
    Assert-FeedRejected @{ Kind='compatibility'; Rules=@($route) * 17 } '16 条'
    Assert-FeedRejected @{ Kind='compatibility'; Rules=@($pause + @{ target='0.3.0' }) } '字段'
    Assert-FeedRejected @{ Kind='compatibility'; Rules=@($pause + @{ entry='Other.exe' }) } '重启入口'
    foreach ($invalid in '0.2.1','0.3.0-beta.10','0.3.1-beta.1') {
        $bad = $route.Clone()
        $bad.target = $invalid
        Assert-FeedRejected @{ Kind='compatibility'; Rules=@($bad) } '过渡版本需高于'
    }
    $null = & $generator -Kind compatibility -Empty -OutputDirectory "$repository/empty" -Thumbprint $temporaryCert.Thumbprint
    if ((Read-VerifiedDocument "$repository/empty/compatibility.json").items.Count) { throw '撤回后还有规则。' }
    Write-Output '通过过渡版本、渠道、范围重叠、暂停和撤回检查。'

    $payload = [IO.Directory]::CreateDirectory("$repository/app").FullName
    $null = [IO.Directory]::CreateDirectory("$payload/Artwork/Fonts")
    $null = [IO.Directory]::CreateDirectory("$payload/Licenses")
    foreach ($name in 'SideStage.exe','SideStage.SessionAgent.exe','SideStage.Updater.exe',
        'Artwork/Fonts/HarmonyOS_Sans_SC_Regular.ttf','Artwork/Fonts/HarmonyOS_Sans_SC_Bold.ttf',
        'Artwork/Fonts/LICENSE_Fonts.txt','Licenses/SideStage-LICENSE.txt','Licenses/UpdateSources.txt') {
        [IO.File]::WriteAllText("$payload/$name", "test $name")
    }
    $package = "$repository/artifacts/releases/0.3.0/SideStage-0.3.0-Setup-x64.exe"
    $build = [guid]::NewGuid().ToString('N')
    $null = & "$PSScriptRoot/../windows/New-InstallManifest.ps1" -Directory $payload -Installer $package -BuildId $build -Signer $rsa
    $manifestPath = "$repository/artifacts/releases/0.3.0/install-manifest.json"
    $manifest = Read-VerifiedDocument $manifestPath
    if ($manifest.kind -cne 'sidetto/v2/manifest' -or $manifest.version -cne '0.3.0' -or
        $manifest.architecture -cne 'win-x64' -or $manifest.build -cne $build -or $manifest.files.Count -ne 8 -or
        $manifest.sha256 -cne $next.release.sha256 -or $manifest.size -ne $next.release.size -or
        $manifest.installer -cne $next.release.installer) { throw '文件清单与发行记录不匹配。' }
    foreach ($entry in $manifest.files) {
        $file = Get-Item -LiteralPath "$payload/$($entry.path)"
        if ($entry.path.Contains('\') -or $entry.size -ne $file.Length -or
            $entry.sha256 -ne (Get-FileHash -LiteralPath $file.FullName).Hash) { throw "文件记录不匹配 $($entry.path)" }
    }
    if ($ExportFixtures) {
        # 给本地 Linux 验收使用。只复制测试公钥和签名结果，测试私钥随本进程释放。
        $destination = New-Item -ItemType Directory -Path $ExportFixtures
        Copy-Item -LiteralPath "$repository/result/public.pem","$repository/result/notices.json",
            "$repository/result/compatibility.json","$output/updates.json",$manifestPath -Destination $destination.FullName
        $null = & "$PSScriptRoot/../windows/New-InstallManifest.ps1" -Directory $payload -Installer $package `
            -BuildId ([guid]::NewGuid().ToString('N')) -Signer $rsa
        Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $destination.FullName 'rebuilt.json')
        # 服务器按秒比较签发时间，撤回规则要比第一次签发晚。
        while ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() -le $policy.issued) { Start-Sleep -Milliseconds 100 }
        $null = & $generator -Kind compatibility -Empty -OutputDirectory "$repository/withdraw" -Thumbprint $temporaryCert.Thumbprint
        Copy-Item -LiteralPath "$repository/withdraw/compatibility.json" -Destination (Join-Path $destination.FullName 'withdraw.json')
    }
    Write-Output '通过安装文件清单签名、构建标识、安装包与 8 个文件的逐项核对。'

    $mismatch = $true
    Assert-FeedRejected @{ Kind='compatibility'; Rules=@($route) } '公开附件与本地发行文件不一致'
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
