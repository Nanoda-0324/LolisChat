# 打一个发布用的 zip：dist\LolisChat-<版本>.zip（给了 -Label 是 LolisChat-<版本>-<标签>.zip）。
# zip 里：LolisChat 文件夹（就是创意工坊上那份 mod 的样子）、安装.bat + install.ps1（找到 VPet、复制进 VPet\mod）、安装说明.txt；
# 给了 -Label 再加一份 内测说明.txt。手动装：把 LolisChat 文件夹放进 VPet\mod，在 VPet 的 MOD 管理里启用、允许代码，重启 VPet。
# 版本号从 LolisChat.csproj 读；mod\info.lps 的 ver、编出来的 dll 和它对不上就不打包。
param(
    # 不重新编译，直接用 bin\Release 里现成的 dll
    [switch]$NoBuild,
    # 给朋友试的版本：文件名带上它（比如「内测」），并附上 tools\installer\内测说明.txt
    [string]$Label
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

[xml]$proj = Get-Content "$root\LolisChat.csproj" -Encoding UTF8
$ver = @($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $ver) { throw 'LolisChat.csproj 里没写 <Version>' }
$n = $ver.Split('.') | ForEach-Object { [int]$_ }
$lpsVer = $n[0] * 10000 + $n[1] * 100 + $n[2]   # VPet 的写法：2.0.0 → 20000
$info = Get-Content "$root\mod\info.lps" -Raw -Encoding UTF8
if ($info -notmatch "ver#$($lpsVer):\|") { throw "mod\info.lps 的 ver 应该是 $lpsVer（版本 $ver），先改成一致" }

if (-not $NoBuild) {
    dotnet build "$root\LolisChat.csproj" -c Release -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw '编译失败' }
}
$dll = "$root\bin\Release\LolisChat.dll"
if (-not (Test-Path $dll)) { throw '没有 bin\Release\LolisChat.dll：先编译（去掉 -NoBuild）' }
$dllVer = (Get-Item $dll).VersionInfo.ProductVersion
. (Join-Path $root 'tools\PackageVersion.ps1')
if (-not (Test-LolisPackageVersion $ver $dllVer)) { throw "dll 的版本是 $dllVer，不是 $ver：重新编译" }

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist 'stage'
$mod = Join-Path $stage 'LolisChat'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $mod 'plugin') | Out-Null
Copy-Item "$root\mod\info.lps" $mod
Copy-Item "$root\mod\icon.png" $mod
Copy-Item "$root\mod\pet", "$root\mod\theme", "$root\mod\lolischat" $mod -Recurse
Copy-Item $dll (Join-Path $mod 'plugin')
Copy-Item "$root\libs\0Harmony.dll" (Join-Path $mod 'plugin')
Copy-Item "$root\LICENSE" (Join-Path $mod 'LICENSE.txt')
Copy-Item "$root\libs\THIRD-PARTY.md" $mod
# 会被 VPet 的代码插件检测拦下的，不打包
powershell -NoProfile -ExecutionPolicy Bypass -File "$root\tools\ModCheck.ps1" -Mod $mod -Quiet
if ($LASTEXITCODE -eq 1) { throw '这一版会被 VPet 的代码插件检测拦下，不打包' }
# 安装器和说明放在 zip 最外层（LolisChat 文件夹旁边），不进 mod 文件夹
$installer = Join-Path $root 'tools\installer'
Copy-Item (Join-Path $installer '安装.bat'), (Join-Path $installer 'install.ps1'), (Join-Path $installer '安装说明.txt') $stage
if ($Label) { Copy-Item (Join-Path $installer '内测说明.txt') $stage }

# 一个个文件写进 zip，路径分隔符用 /（Windows PowerShell 自带的 Compress-Archive 和 CreateFromDirectory 写的是 \，不合 zip 的规矩）
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $dist ("LolisChat-$ver" + $(if ($Label) { "-$Label" } else { '' }) + '.zip')
if (Test-Path $zip) { Remove-Item $zip -Force }
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $stage -Recurse -File) {
        $name = $f.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, [System.IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $archive.Dispose() }
Remove-Item $stage -Recurse -Force

$size = [math]::Round((Get-Item $zip).Length / 1KB)
Write-Host "打好了：$zip（$size KB，dll 版本 $dllVer）"
