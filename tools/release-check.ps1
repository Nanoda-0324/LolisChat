# 发布前检查：一条命令跑完，步骤和背景见 docs\发布检查.md。
#   编译插件（0 警告）→ VPet 的代码插件检测会不会拦 → 跑测试 → 要发布的文件里搜密钥和私人信息 → 不该进仓库的文件 → 工作区都提交了没有。
# 私人信息：要搜的词放在仓库外面的文件里，一行一个（名字、学校、用户名、常用网址、账号号码……），# 开头是注释；
#   默认 %USERPROFILE%\.lolischat\private-words.txt。词表本身千万别放进仓库。
param(
    [string]$WordsFile = (Join-Path $env:USERPROFILE '.lolischat\private-words.txt'),
    # 连提交历史一起搜密钥和私人词（公开时压成一个新起点的话，历史不公开，可以不搜）
    [switch]$History,
    # 不编译、不跑测试（只搜文件）
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$problems = New-Object System.Collections.Generic.List[string]
function Step($name) { Write-Host "`n== $name ==" }
function Bad($msg) { $problems.Add($msg); Write-Host "  × $msg" -ForegroundColor Red }
function Good($msg) { Write-Host "  √ $msg" -ForegroundColor Green }
function Note($msg) { Write-Host "  · $msg" -ForegroundColor Yellow }

if (-not $NoBuild) {
    Step '编译插件（警告算错）'
    dotnet build LolisChat.csproj -c Release -nologo -v q --no-incremental -warnaserror | Out-Null
    if ($LASTEXITCODE -ne 0) { Bad '编译没过，或者有警告（去掉 -v q 再编一遍看是哪条）' } else { Good '编译过了，0 个警告' }

    Step '编译子 mod'
    foreach ($p in Get-ChildItem addons -Directory) {
        dotnet build $p.FullName -c Release -nologo -v q -warnaserror | Out-Null
        if ($LASTEXITCODE -ne 0) { Bad "$($p.Name) 编译没过，或者有警告" } else { Good "$($p.Name) 编译过了" }
    }

    Step 'VPet 的代码插件检测'
    $said = powershell -NoProfile -ExecutionPolicy Bypass -File tools\ModCheck.ps1 -Quiet
    if ($LASTEXITCODE -eq 0) { Good '不会被拦' } elseif ($LASTEXITCODE -eq 1) { Bad ('会被拦下，整个 mod 不加载：' + (($said | Select-Object -Skip 3 -First 4) -join ' ')) } else { Bad ('没查成：' + ($said -join ' ')) }

    Step '跑测试'
    $test = dotnet run --project tests/CoreTest -c Release 2>&1
    if ($LASTEXITCODE -ne 0) { Bad ('测试没过：' + (($test | Select-String 'FAIL') -join '；')) } else { Good '全部通过' }
}

$files = git -c core.quotepath=false ls-files   # 中文文件名不转义
$text = $files | Where-Object { $_ -notmatch '\.(dll|png|jpg|jpeg|gif|zip|ico)$' }

Step '密钥'
# 测试里的假密钥都带 abcd（或者它的 base64 QUJDRE），不算；AWS 文档里的样例、DPAPI 密文固定的开头也不算
$keyRx = '(?<![A-Za-z])(sk|tvly)-[A-Za-z0-9_\-]{20,}|dpapi:[A-Za-z0-9+/=]{20,}|Bearer\s+[A-Za-z0-9._\-]{24,}|AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY-----(?!\\nabc\\n)'
$hits = foreach ($f in $text) {
    Select-String -Path $f -Pattern $keyRx -AllMatches -Encoding UTF8 -ErrorAction SilentlyContinue | ForEach-Object {
        foreach ($m in $_.Matches) { if ($m.Value -notmatch '(?i)abcd|QUJDRE|EXAMPLE$|^dpapi:AQAAANCMnd8BFdERjHoAwE$') { "$($_.Path.Substring($root.Length + 1)):$($_.LineNumber)" } }
    }
}
if ($hits) { $hits | Select-Object -Unique | ForEach-Object { Bad "像真密钥：$_" } } else { Good '要发布的文件里没有像真密钥的串（测试里的假密钥除外）' }
if ($History) {
    $inHistory = git log -p --all --no-color | Select-String -Pattern $keyRx -AllMatches | ForEach-Object { $_.Matches } | Where-Object { $_.Value -notmatch '(?i)abcd|QUJDRE|EXAMPLE$|^dpapi:AQAAANCMnd8BFdERjHoAwE$' } | Select-Object -First 5
    if ($inHistory) { Bad ('提交历史里有像真密钥的串（' + (($inHistory | ForEach-Object { $_.Value.Substring(0, 6) + '…' }) -join '、') + '）：公开时别带历史') } else { Good '提交历史里也没有' }
}

Step '私人信息'
if (-not (Test-Path $WordsFile)) {
    Note "没有词表 $WordsFile：建一个，一行一个要搜的词（名字、学校、用户名、常用网址、账号号码……）"
} else {
    $words = Get-Content $WordsFile -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') }
    $found = 0
    foreach ($w in $words) {
        $where = git -c core.quotepath=false grep -n -i -F -e $w -- . 2>$null
        if ($where) { $found++; $where | Select-Object -First 5 | ForEach-Object { Bad ("「" + $w.Substring(0, [Math]::Min(2, $w.Length)) + "…」出现在 " + ((($_ -split ':', 3)[0..1]) -join ':')) } }
        if ($History -and (git log --all -S $w --oneline 2>$null)) { $found++; Bad ("「" + $w.Substring(0, [Math]::Min(2, $w.Length)) + "…」在提交历史里出现过：公开时别带历史") }
    }
    if ($found -eq 0) { Good "词表里的 $($words.Count) 个词都没出现" }
    $authors = git log --format='%an <%ae>' | Sort-Object -Unique
    Note ('提交作者：' + ($authors -join '、') + '（公开前确认是想公开的名字）')
}

Step '不该进仓库的文件'
$allowedBinary = @('libs/0Harmony.dll', 'mod/icon.png')
foreach ($f in $files) {
    if ($f -match '\.(dll|exe|zip|pdb)$' -and $allowedBinary -notcontains $f) { Bad "二进制文件：$f" }
    if ($f -match '(^|/)(\.env|.*\.local\.props|.*\.key|settings\.json|config\.json|models\.json|mcp\.json)$') { Bad "像是本机配置或密钥：$f" }
    if ($f -match '^docs/images/' -and $f -notmatch '\.(png|jpg|gif)$') { Bad "docs/images 里不是图：$f" }
    $size = (Get-Item $f).Length
    if ($size -gt 1MB -and $allowedBinary -notcontains $f) { Bad ("太大（{0:N0} KB）：$f" -f ($size / 1KB)) }
}
if (-not ($problems | Where-Object { $_ -match '二进制|本机配置|太大|docs/images' })) { Good "$($files.Count) 个文件，没有不该进的" }

if (-not ([xml](Get-Content LolisChat.csproj -Encoding UTF8)).Project.PropertyGroup.RepositoryUrl) { Note 'LolisChat.csproj 的 RepositoryUrl 还空着：「关于」页不显示 GitHub 链接' }

Step '工作区'
$dirty = git status --porcelain
if ($dirty) { Bad ('还有没提交的改动：' + (($dirty | Select-Object -First 5) -join '；')) } else { Good '都提交了' }

Write-Host ''
if ($problems.Count -gt 0) { Write-Host "有 $($problems.Count) 个问题，先处理再发布。" -ForegroundColor Red; exit 1 }
Write-Host '都过了。接下来见 docs\发布检查.md：打包、自己装一遍、打 tag、发布。' -ForegroundColor Green
