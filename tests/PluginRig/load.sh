#!/usr/bin/env bash
# LolisChat 自己花多少处理器和内存：他在用电脑、他全屏打游戏各看一段（Git Bash 里跑，约一分半，不花钱）
#   [LOAD_SECONDS=25] bash tests/PluginRig/load.sh
# 场景在 Load.cs。只量不判对错；改了心跳上的事、全屏让路以后，和改之前的对着看。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/load.XXXXXX")")
"$EXE" load "$OUT/dll/now" "$W"
