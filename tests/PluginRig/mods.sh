#!/usr/bin/env bash
# 插件协议对不对：编译 examples/HelloLolis，和真的 LolisChat 装在一起跑一遍——登记的补没补上、照原话说、开主面板、听事件（Git Bash 里跑，约四十秒，不花钱）
#   bash tests/PluginRig/mods.sh
# 场景在 Mods.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
dotnet build "$REPO/examples/HelloLolis" -c Release -v q -nologo -o "$OUT/dll/example" | grep -E "error|warning" && exit 1
W=$(cygpath -m "$(mktemp -d "$OUT/mods.XXXXXX")")
EXAMPLE="$OUT/dll/example/HelloLolis.dll" "$EXE" mods "$OUT/dll/now" "$W"
