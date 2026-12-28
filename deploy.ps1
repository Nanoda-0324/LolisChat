# 编译并部署到 VPet\mod\LolisChat。
# dll 被占用时先改名旧文件再拷（加载器允许 Move）。
# -Restart：通过 LolisChat 的重启通道让 VPet 自己存档重启，并等到新实例日志里出现"就绪"。
#   重启会打断她手上的活，不会接着干。她正在画画时不重启（那张图会白画），非要重启加 -Force。
param(
    # VPet 安装目录：不填就按 环境变量 LOLISCHAT_VPET → LolisChat.local.props → Steam 默认位置 的顺序找
    [string]$VPet = '',
    [switch]$Restart,
    [switch]$Force,
    [int]$TimeoutSec = 120
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
. (Join-Path $root 'tools\VPetDir.ps1')
$VPet = Find-VPet $VPet
dotnet build "$root\LolisChat.csproj" -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
# VPet 自己的代码插件检测会拦的，不装上去（装上去她就整个不见了）
powershell -NoProfile -ExecutionPolicy Bypass -File "$root\tools\ModCheck.ps1" -VPet $VPet -Quiet
if ($LASTEXITCODE -eq 1) { throw '这一版会被 VPet 的代码插件检测拦下，没有部署，VPet 里还是原来那版。' }
if ($LASTEXITCODE -ne 0) { Write-Host '（没查成 VPet 会不会拦，照样部署：装上后看一眼她在不在）' }

$mod = Join-Path $VPet 'mod\LolisChat'
$plugin = Join-Path $mod 'plugin'
New-Item -ItemType Directory -Force $plugin | Out-Null
# 工坊更新要作者号对得上（VPet 上传时写进装好的那份 info.lps）。它是 Steam 账号的号码，不进仓库，所以盖过去之前先留着
$info = Join-Path $mod 'info.lps'
$author = if ((Test-Path $info) -and ((Get-Content $info -Raw -Encoding UTF8) -match 'authorid#([1-9]\d*):\|')) { $Matches[1] }
Copy-Item "$root\mod\info.lps" $mod -Force
if ($author) { [IO.File]::WriteAllText($info, ([IO.File]::ReadAllText($info) -replace 'authorid#0:\|', "authorid#${author}:|")) }
Copy-Item "$root\mod\icon.png" $mod -Force
Copy-Item "$root\mod\pet", "$root\mod\theme", "$root\mod\lolischat" $mod -Recurse -Force

$dst = Join-Path $plugin 'LolisChat.dll'
# 正在跑的 dll 被占用但允许改名 → 挪成 .prev；
# 要是 .prev 本身才是正在跑的那个（上次只部署没重启），挪不动，说明 $dst 没被占用，直接覆盖即可。
if (Test-Path $dst) {
    try { Move-Item $dst "$dst.prev" -Force -ErrorAction Stop }
    catch { Write-Host '（.prev 正被占用：上次部署还没重启，直接覆盖未加载的 dll）' }
}
Copy-Item "$root\bin\Release\LolisChat.dll" $dst -Force
$harmony = Join-Path $plugin '0Harmony.dll'
if (-not (Test-Path $harmony)) { Copy-Item "$root\libs\0Harmony.dll" $harmony -Force }
Write-Host "已部署到 $plugin"

if (-not $Restart) { Write-Host '未重启：新 dll 要等 VPet 重启后才生效（可加 -Restart）。'; return }

$data = Join-Path $env:APPDATA 'LolisChat'
# 测试新装时，mod 文件夹里的 data-dir.txt 会把数据目录换到别处：重启通道和日志也跟着去那里
$redirect = Join-Path $mod 'data-dir.txt'
if (Test-Path $redirect) {
    $line = Get-Content $redirect -Encoding UTF8 | Where-Object { $_.Trim() -and -not $_.Trim().StartsWith('#') } | Select-Object -First 1
    if ($line) { $data = [Environment]::ExpandEnvironmentVariables($line.Trim().Trim('"')); Write-Host "数据目录（data-dir.txt）：$data" }
}
# 日志在哪：2.0 布局在 logs\log.txt，1.x 在根目录（重启时可能正好搬家，等就绪时两处都看）
function Get-LolisLog { $n = Join-Path $data 'logs\log.txt'; if (Test-Path $n) { $n } else { Join-Path $data 'log.txt' } }
$log = Get-LolisLog
$old = Get-Process -Name 'VPet-Simulator.Windows' -ErrorAction SilentlyContinue | Select-Object -First 1
# VPet 没开就只放好 dll，不替他启动：从 Steam 启动时要是登录的不是平时那个账号，Steam 的自动云同步会把 VPet 文件夹里的设置和存档换成那个账号的
if (-not $old) { Write-Host 'VPet 没在运行：新 dll 已放好，下次打开 VPet 时生效（不自动启动）。'; return }
else {
    $hasChannel = (Test-Path $log) -and (Select-String -Path $log -Pattern '重启通道就绪' -Encoding UTF8 -Quiet)
    if (-not $hasChannel) { throw '当前运行的 LolisChat 还没有重启通道（旧版本），这一次需要手动重启 VPet。' }
    $paint = Get-Content $log -Encoding UTF8 -Tail 2000 | Where-Object { $_ -match 'LolisChat .*启动 =|画画：(开始|他点名要|画好了|这张是|仓库里没有能拿的|从仓库拿|没画|「.+」中途停了)' } | Select-Object -Last 1
    if (-not $Force -and $paint -match '画画：(开始|他点名要)') { throw "她正在画画，先不重启（新 dll 已放好）：$paint" }
    Set-Content -Path (Join-Path $data 'restart.request') -Value (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') -Encoding ASCII
    Write-Host "已发重启请求，等待 PID $($old.Id) 退出…"
    if (-not $old.WaitForExit($TimeoutSec * 1000)) { throw "VPet 在 $TimeoutSec 秒内没有退出，请检查 log.txt。" }
}

$since = Get-Date
$deadline = $since.AddSeconds($TimeoutSec)
do {
    Start-Sleep 2
    $ready = $false
    $log = Get-LolisLog
    if (Test-Path $log) {
        $last = Get-Content $log -Encoding UTF8 -Tail 30 | Where-Object { $_ -match '就绪：' } | Select-Object -Last 1
        if ($last -and $last -match '^\[(.+?)\]' -and [datetime]$Matches[1] -ge $since.AddSeconds(-5)) { $ready = $true }
    }
} until ($ready -or (Get-Date) -gt $deadline)
if ($ready) { Write-Host "重启完成：$last" } else { throw "等了 $TimeoutSec 秒没看到新的就绪日志，请检查 VPet 是否启动、mod 是否启用。" }
