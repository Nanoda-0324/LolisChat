#!/usr/bin/env bash
# 右下角的卡片在全屏时闪不闪（Git Bash 里跑，一分钟，不花钱）
#   bash tests/PluginRig/cards.sh
# 场景在 Cards.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/cards.XXXXXX")")
"$EXE" cards "$OUT/dll/now" "$W"
