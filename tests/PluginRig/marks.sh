#!/usr/bin/env bash
# 里程碑对不对：装上时补齐、正好那天提一次、存不进去不乱报、重启不报第二遍（Git Bash 里跑，约二十秒，不花钱）
#   bash tests/PluginRig/marks.sh
# 场景在 Marks.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/marks.XXXXXX")")
"$EXE" marks "$OUT/dll/now" "$W" && LOLIS_RIG_SHOTS= "$EXE" marks "$OUT/dll/now" "$W"
