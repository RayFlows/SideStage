<#
.SYNOPSIS
    从指定标签的公开附件中找出唯一匹配的安装包，供同步和下载首页共用。
#>
param([Parameter(Mandatory)] $Release, [Parameter(Mandatory)][string] $Tag)
if ($Release.tag_name -cne $Tag -or $Release.draft -ne $false -or
    $Tag -cnotmatch '\Av?\d+\.\d+\.\d+(?:-(?:alpha|beta|rc)\.\d+)?\z') {
    throw '无法确认公开发行标签。'
}
$version = $Tag -creplace '^v', ''
$names = @("SideStage-$version-Setup-x64.exe", "Sidetto-$version-Setup-x64.exe")
$found = @($Release.assets | Where-Object { $_.name -cin $names })
if ($found.Count -ne 1 -or $found[0].size -le 0) { throw "$Tag 需要唯一且完整的安装包。" }
return $found[0].name
