# LolisChat 安装：把旁边的 LolisChat 文件夹复制进 VPet 的 mod 文件夹（VPet\mod\LolisChat）。
# 只做这一件事：不改 VPet 的设置、不碰存档、不联网。找不到 VPet 会让你自己选文件夹。
# 由「安装.bat」调用（批处理里只能写英文文件名，所以这个叫 install.ps1）；也可以右键「使用 PowerShell 运行」。
$ErrorActionPreference = 'Stop'

function Stop-Here([string]$text, [int]$code = 1) {
    Write-Host ''
    Write-Host $text
    Write-Host ''
    Read-Host '按回车关闭' | Out-Null
    exit $code
}

$src = Join-Path $PSScriptRoot 'LolisChat'
if (-not (Test-Path (Join-Path $src 'info.lps'))) {
    Stop-Here '安装程序旁边没有 LolisChat 文件夹。请先把压缩包全部解压，再双击「安装.bat」。'
}

# 找 VPet：Steam 装在哪（注册表）→ 各个游戏库（libraryfolders.vdf）→ steamapps\common\VPet
function Find-VPet {
    $steam = @()
    foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam') {
        try {
            $p = Get-ItemProperty $key -ErrorAction Stop
            foreach ($name in 'SteamPath', 'InstallPath') { if ($p.$name) { $steam += ($p.$name -replace '/', '\') } }
        }
        catch { }
    }
    $libraries = @()
    foreach ($s in ($steam | Select-Object -Unique)) {
        $libraries += $s
        $vdf = Join-Path $s 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) {
            foreach ($m in [regex]::Matches((Get-Content $vdf -Raw -Encoding UTF8), '"path"\s+"([^"]+)"')) {
                $libraries += ($m.Groups[1].Value -replace '\\\\', '\')
            }
        }
    }
    foreach ($lib in ($libraries | Select-Object -Unique)) {
        $dir = Join-Path $lib 'steamapps\common\VPet'
        if (Test-Path (Join-Path $dir 'VPet-Simulator.Windows.exe')) { return $dir }
    }
    return $null
}

function Pick-VPet {
    Write-Host '没有自动找到 VPet。请在弹出的窗口里选择 VPet 的安装文件夹（里面有 VPet-Simulator.Windows.exe）。'
    try {
        Add-Type -AssemblyName System.Windows.Forms
        $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
        $dlg.Description = '选择 VPet 的安装文件夹（里面有 VPet-Simulator.Windows.exe）'
        if ($dlg.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { return $dlg.SelectedPath }
        return $null
    }
    catch {
        return (Read-Host '无法打开选择窗口。请把 VPet 安装文件夹的路径粘贴到这里，按回车')
    }
}

Write-Host 'LolisChat 安装'
Write-Host '--------------'
$vpet = Find-VPet
if (-not $vpet) { $vpet = Pick-VPet }
if (-not $vpet -or -not (Test-Path (Join-Path $vpet 'VPet-Simulator.Windows.exe'))) {
    Stop-Here '这个文件夹里没有 VPet-Simulator.Windows.exe，所以没有安装。可以手动把 LolisChat 文件夹复制到「VPet 安装文件夹\mod」里。'
}
Write-Host "VPet 在：$vpet"

# VPet 开着时插件文件被占着，复制不进去
while (Get-Process -Name 'VPet-Simulator.Windows' -ErrorAction SilentlyContinue) {
    Read-Host 'VPet 正在运行。请先关闭它，再按回车继续' | Out-Null
}

$dst = Join-Path $vpet 'mod\LolisChat'
$update = Test-Path (Join-Path $dst 'info.lps')
try {
    New-Item -ItemType Directory -Force $dst | Out-Null
    Copy-Item -Path (Join-Path $src '*') -Destination $dst -Recurse -Force
}
catch {
    Stop-Here "复制失败：$($_.Exception.Message)`n可以手动把 LolisChat 文件夹复制到「$vpet\mod」里。"
}

Write-Host ''
Write-Host ($(if ($update) { "更新完成：$dst（你的聊天记录和设置在 %APPDATA%\LolisChat，没有改动）" } else { "安装完成：$dst" }))
Write-Host ''
Write-Host '接下来：'
Write-Host '  1. 从 Steam 打开 VPet。'
Write-Host '  2. 右键桌宠 → 系统 → 设置面板 → MOD管理，选中 LolisChat：'
Write-Host '     点「启用该模组」，再点「启用代码插件」（LolisChat 是代码插件，需要允许它运行），然后重启 VPet。'
Write-Host '  3. 重启后，设置面板 → 聊天设置：「使用模式」选「自定义聊天接口」，下面的下拉框选「LolisChat」。'
Write-Host '  4. LolisChat 的新手引导会自动弹出：填写模型接口的地址和密钥，就能聊天了。'
Write-Host ''
Write-Host '遇到问题：设置 → 关于 LolisChat →「导出诊断报告」，把报告发给作者。'
Stop-Here '' 0
