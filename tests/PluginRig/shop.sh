#!/usr/bin/env bash
# 小铺对不对：开张、得星糖、换、试一试、开关、圣诞当天送、重启、存档坏了、别人的内容包（Git Bash 里跑，约一分钟，不花钱）
#   bash tests/PluginRig/shop.sh [小铺 过节 内容包 主题]
#   LOLIS_RIG_SHOTS=文件夹 bash tests/PluginRig/shop.sh 出图 各页      只出图不对答案：每一件主面板皮肤、各种角落卡片、每一栏、设置每一页
# 场景在 Shop.cs，主题（VPet 界面跟着皮肤、飘落、小卡片）在 Themes.cs；设 LOAD_SECONDS=秒数 顺手量一下飘落费不费。有一条不对就返回 1。设 LOLIS_RIG_SHOTS=文件夹：顺手把小铺一栏、穿上新样子的回忆册和聊天存成 PNG（全是编的）。
. "$(dirname "$0")/build.sh"
build
export LOLIS_REPO=$(cygpath -m "$(cd "$(dirname "$0")/../.." && pwd)")
W=$(cygpath -m "$(mktemp -d "$OUT/shop.XXXXXX")")
[ $# -gt 0 ] || set -- 小铺 过节 内容包 主题
one() {
  PART=$1 "$EXE" shop "$OUT/dll/now" "$W/$1" || return 1
  [ "$1" = 小铺 ] || return 0
  echo "== 重启，存档退回换之前"; PART=退回 "$EXE" shop "$OUT/dll/now" "$W/$1" || return 1
  echo "== 重启，存档没了"; PART=没了 "$EXE" shop "$OUT/dll/now" "$W/$1"
}
ok=0; pids=()
for p in "$@"; do one "$p" > "$W/$p.txt" 2>&1 & pids+=($!); done
for i in "${!pids[@]}"; do wait "${pids[$i]}" || ok=1; done
for p in "$@"; do echo "== $p"; cat "$W/$p.txt"; done
exit $ok
