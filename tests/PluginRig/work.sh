#!/usr/bin/env bash
# 工作台逐项确认：从聊天带来的活，写文件、跑命令前真的弹窗问，点哪个就怎么做，叫停时窗口跟着关（Git Bash 里跑，约二十秒，窗口开在屏幕外面，不花钱）
#   bash tests/PluginRig/work.sh
#   PICS=某个文件夹 bash tests/PluginRig/work.sh      不走剧本，只把几种确认窗口画成图存进去
# 场景在 Work.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
"$EXE" work "$OUT/dll/now" "$(cygpath -m "$(mktemp -d "$OUT/work.XXXXXX")")"
