#!/usr/bin/env bash
# 主面板的侧栏和新栏目对不对：收起侧栏记得住，相册按哪天解锁的分堆、能折叠、点了去原版图库，她的画在相册里（Git Bash 里跑，约二十秒，不花钱）
#   bash tests/PluginRig/panes.sh
# 场景在 Panes.cs。有一条不对就返回 1。设 LOLIS_RIG_SHOTS=文件夹：顺手把各栏的样例（全是编的）存成 PNG。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/panes.XXXXXX")")
"$EXE" panes "$OUT/dll/now" "$W"
