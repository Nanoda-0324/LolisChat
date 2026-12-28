#!/usr/bin/env bash
# 「小助手」开着、关着，各发出去什么？（Git Bash 里跑，约一分钟）
#   bash tests/PluginRig/compare.sh [基线提交，默认 ce94eaf] [再加跑的「提交:状态」……]
# 三件事：开着时和基线开着时一字不差；关着时聊天请求里连收起来的工具名都不出现，开过、留着提醒再关掉也和没开过一样；工作台的请求一直不变。
# 现在的工作区和每个旧提交各编译一份，各状态各跑一遍，比的是最终请求体；结果在 $OUT/结果.txt，抓到的请求在 $OUT/compare.XXXXXX/got。
# 前面加 LEAN=1：打开「精简上下文、精简工具」再比一遍（两条路拼请求的方式不一样，都要跑）。
# 状态的意思见 Requests.cs。基线里这个开关、调试命令得叫「小助手」（86605cd 以后）。有意改了开着时的请求，就把默认基线换成改完的那个提交。
. "$(dirname "$0")/build.sh"
BASE=${1:-ce94eaf}; shift || true
build "$BASE" "${@%%:*}"

one() { # 提交:状态[:第几遍]
  local v=${1%%:*} s=${1#*:} n=${1//:/-}; s=${s%%:*}
  run() { "$EXE" "$OUT/dll/$v" "$RUN/run/$n" "$1" "$RUN/got/$n" >> "$RUN/log/$n.txt" 2>&1 || echo "没跑成：$n（$(grep -m1 Exception "$RUN/log/$n.txt")）"; }
  [ "$s" = restarted ] && run kept-quit     # 先开着定一个提醒、关掉、退出，再开第二次
  [ "$s" = on-restarted ] && run on-quit    # 先打开、退出，再开第二次
  run "$s"
}
RUN=$(cygpath -m "$(mktemp -d "$OUT/compare.XXXXXX")"); mkdir -p "$RUN/run" "$RUN/got" "$RUN/log"   # 每次新开一个文件夹，不清上次的
export OUT EXE RUN; export -f one
SAME="on on-restarted workbench draft project-gone"
printf '%s\n' $(for s in off $SAME; do echo $BASE:$s now:$s; done) $BASE:on:again now:on-off now:kept now:note now:restarted "$@" | xargs -P 6 -I{} bash -c 'one {}'

{
  echo "== 自检：基线跑两遍应该一样，开着和关着应该不一样"
  "$EXE" diff "$RUN" "$BASE-on" "$BASE-on-again" !now-off
  echo "== 开着（刚打开的、启动时就开着的）和工作台那几种场景，对 $BASE"
  for s in $SAME; do "$EXE" diff "$RUN" "$BASE-$s" "now-$s"; done
  echo "== 关着：聊天请求里没有替他办事的工具"
  "$EXE" pure "$RUN" now-off now-on
  echo "== 开过再关、留着提醒、留着回执、重启过：和没开过一样"
  "$EXE" diff "$RUN" now-off now-on-off now-kept now-note now-restarted
  [ $# -gt 0 ] && { echo "== 加跑的，对现在关着时"; "$EXE" diff "$RUN" now-off "${@//:/-}"; }
} | tee "$OUT/结果.txt"
! grep -q "^不对  now\|^不对  $BASE" "$OUT/结果.txt"
