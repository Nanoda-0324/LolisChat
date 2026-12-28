#!/usr/bin/env bash
# 第一次用的人照着「从零到第一句话」走一遍：空的数据目录、假接口，从引导走到她的第一句话出现在气泡里（Git Bash 里跑，约半分钟，窗口开在屏幕外面，不花钱）
#   bash tests/PluginRig/first.sh            设 LOLIS_RIG_SHOTS=文件夹：把引导五步、设置的每一页（刚装好的样子）存成图
# 场景在 Newcomer.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
"$EXE" first "$OUT/dll/now" "$(cygpath -m "$(mktemp -d "$OUT/first.XXXXXX")")"
