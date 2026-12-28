# 独立验证版本判断，不调用打包、部署或联网。
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\tools\PackageVersion.ps1')
foreach ($actual in @('2.0.1', '2.0.1+abcdef', '2.0.1+build.12-x')) {
    if (-not (Test-LolisPackageVersion '2.0.1' $actual)) { throw "误拒绝 $actual" }
}
foreach ($actual in @('2.0.10', '2.0.10+abcdef', '2.0.1.0', '2.0.1-rc.1', '2.0.1+', '2.0.1+a..b', '')) {
    if (Test-LolisPackageVersion '2.0.1' $actual) { throw "误接受 $actual" }
}
Write-Output '打包版本判断 10 项通过'
