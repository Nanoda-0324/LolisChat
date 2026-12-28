#!/usr/bin/env bash
# 小游戏对不对：从菜单开局点到底、她来叫他玩、全屏、关掉、没装动作包（Git Bash 里跑，一分半钟，不花钱）
#   bash tests/PluginRig/play.sh [玩 叫 自来 时候 没装]
#   LOLIS_RIG_SHOTS=文件夹：顺手把卡片的几种样子存成图
# 场景在 Play.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/play.XXXXXX")")
[ $# -gt 0 ] || set -- 玩 叫 自来 时候 没装
n=0; ok=0; pids=()
for p in "$@"; do n=$((n+1)); PART=$p "$EXE" play "$OUT/dll/now" "$W/$n" > "$W/$n.txt" 2>&1 & pids+=($!); done
for i in "${!pids[@]}"; do wait "${pids[$i]}" || ok=1; done
n=0; for p in "$@"; do n=$((n+1)); echo "== $p"; cat "$W/$n.txt"; done
exit $ok
