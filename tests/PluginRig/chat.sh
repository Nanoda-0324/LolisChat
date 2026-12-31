#!/usr/bin/env bash
# 连着发几条对不对：只问一次、只回一句，聊天页上照样一条一条的；她还在想时又来一条就合起来重想；他在打字就等（Git Bash 里跑，约四十秒，不花钱）
#   bash tests/PluginRig/chat.sh
# 场景在 Chatting.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
"$EXE" chat "$OUT/dll/now" "$(cygpath -m "$(mktemp -d "$OUT/chat.XXXXXX")")"
