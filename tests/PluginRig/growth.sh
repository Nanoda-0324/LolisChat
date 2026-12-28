#!/usr/bin/env bash
# 成长对不对：事件簿里的活数得对，他说到时给她一句，关掉就没有，重启不说第二遍（Git Bash 里跑，约二十秒，不花钱）
#   bash tests/PluginRig/growth.sh
# 场景在 Growing.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/growth.XXXXXX")")
"$EXE" growth "$OUT/dll/now" "$W" && LOLIS_RIG_SHOTS= "$EXE" growth "$OUT/dll/now" "$W"
