#!/usr/bin/env bash
# 日历对不对：过节祝贺一句、面板顶上摆照片、日历一栏；12-31 晚上不睡、倒数、零点说新年快乐、他走开了去睡、没赶上的白天补（Git Bash 里跑，约一分半钟，不花钱）
#   bash tests/PluginRig/festive.sh [圣诞 跨年 晚回来 走开 回顾]
# 场景在 Festive.cs。有一条不对就返回 1。设 LOLIS_RIG_SHOTS=文件夹：顺手把倒数的卡片和日历一栏存成 PNG。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/festive.XXXXXX")")
[ $# -gt 0 ] || set -- 圣诞 跨年 晚回来 走开 回顾
n=0; ok=0; pids=()
for p in "$@"; do n=$((n+1)); PART=$p "$EXE" festive "$OUT/dll/now" "$W/$n" > "$W/$n.txt" 2>&1 & pids+=($!); done
for i in "${!pids[@]}"; do wait "${pids[$i]}" || ok=1; done
n=0; for p in "$@"; do n=$((n+1)); echo "== $p"; cat "$W/$n.txt"; done
exit $ok
