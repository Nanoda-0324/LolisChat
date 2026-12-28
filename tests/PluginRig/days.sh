#!/usr/bin/env bash
# 快几十倍过完一天，数她做了多少动作：真插件、真的 VPet 主控件和全部动画，主人照剧本来（Git Bash 里跑，40 倍时一天约二十五分钟，不花钱）
#   PACK=动作包文件夹 [FAST=40] [DATE=2026-12-28] bash tests/PluginRig/days.sh 剧本……
# 剧本一行一件事，用 Tab 隔开：时刻、做什么、内容、她的回答。做什么：来 走 全屏 窗口 忙 闲 说 摸头 摸身体 拎 喂（吃的 / 喝的 / 礼物）放歌 停歌 调试（跑一条调试命令，内容不带「/调试」）。过了零点接着往上加（25:10）。
# 几个剧本同时跑；每个的表写在 $OUT/days/剧本名.md，她那天的日志在旁边的 .log。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/days.XXXXXX")"); mkdir -p "$OUT/days"
export PACK SMALL="${SMALL:-$OUT/small}" VPET="${VPET:-$(sed -n 's:.*<VPetDir>\(.*\)</VPetDir>.*:\1:p' LolisChat.local.props)}"
pids=(); ok=0
for d in "$@"; do n=$(basename "${d%.*}"); DAY=$d OUTFILE="$OUT/days/$n.md" "$EXE" days "$OUT/dll/now" "$W/$n" > "$W/$n.txt" 2>&1 & pids+=($!); done
for p in "${pids[@]}"; do wait "$p" || ok=1; done
for d in "$@"; do n=$(basename "${d%.*}"); cp "$W/$n/data/logs/log.txt" "$OUT/days/$n.log" 2>/dev/null; cat "$W/$n.txt"; done
exit $ok
