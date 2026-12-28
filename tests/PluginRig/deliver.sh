#!/usr/bin/env bash
# 到点提醒一定送到、只送一次吗？真插件走一遍：断电、存不上、气泡抛错、取消撞上到点……（Git Bash 里跑，约一分钟）
#   bash tests/PluginRig/deliver.sh [旧提交……]     给了旧提交就同时跑它，看那时候哪条不对
# 场景在 Deliveries.cs。现在的工作区有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
[ $# -gt 0 ] && build "$@" || build
W=$(cygpath -m "$(mktemp -d "$OUT/deliver.XXXXXX")")
"$EXE" deliver "$OUT/dll/now" "$W/now" > "$W/now.txt" & now=$!
for c in "$@"; do "$EXE" deliver "$OUT/dll/$c" "$W/$c" > "$W/$c.txt" & done
wait $now; ok=$?; wait
for c in now "$@"; do echo "== $c"; cat "$W/$c.txt"; done
exit $ok
