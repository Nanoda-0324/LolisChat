# 只比较项目的三段版本。允许 SDK 追加提交号等构建元数据，不接受预发布后缀。
function Test-LolisPackageVersion {
    param([string]$Expected, [string]$Actual)
    if ($Expected -notmatch '\A[0-9]+\.[0-9]+\.[0-9]+\z') { return $false }
    $pattern = '\A' + [regex]::Escape($Expected) + '(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z'
    return [regex]::IsMatch($Actual, $pattern)
}
