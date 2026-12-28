# VPet 装在哪：给了就用给的，没给按 环境变量 LOLISCHAT_VPET → LolisChat.local.props → Steam 默认位置 的顺序找。
function Find-VPet {
    param([string]$VPet)
    $props = Join-Path (Split-Path $PSScriptRoot) 'LolisChat.local.props'
    if (-not $VPet) { $VPet = $env:LOLISCHAT_VPET }
    if (-not $VPet -and (Test-Path $props)) {
        $m = Select-String -Path $props -Pattern '<VPetDir>(.+)</VPetDir>' | Select-Object -First 1
        if ($m) { $VPet = $m.Matches[0].Groups[1].Value.Trim() }
    }
    if (-not $VPet) { $VPet = 'C:\Program Files (x86)\Steam\steamapps\common\VPet' }
    if (-not (Test-Path (Join-Path $VPet 'VPet-Simulator.Windows.exe'))) { throw "没找到 VPet：$VPet（用 -VPet 指定，或写进 LolisChat.local.props）" }
    return $VPet
}
