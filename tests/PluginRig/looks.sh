#!/usr/bin/env bash
# 装扮对不对：攒贴纸解锁报一次、换气泡又原样还回去、摸头冒的图案、重启（Git Bash 里跑，约一分钟，不花钱）
#   bash tests/PluginRig/looks.sh
# 场景在 Dressing.cs。有一条不对就返回 1。设 LOLIS_RIG_SHOTS=文件夹：顺手把几种气泡、解锁的卡片、「装扮」那张卡存成 PNG。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/looks.XXXXXX")")
PART=攒 "$EXE" looks "$OUT/dll/now" "$W" && { echo "== 重启"; PART=攒 "$EXE" looks "$OUT/dll/now" "$W"; }
