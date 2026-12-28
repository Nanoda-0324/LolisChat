#!/usr/bin/env bash
# 设置页：改了没存就换页、搜设置、换一条、关窗口都问一声；密钥不自动发给说不准的地址（Git Bash 里跑，约二十秒，窗口开在屏幕外面，不花钱）
#   bash tests/PluginRig/panel.sh
# 场景在 Panel.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
"$EXE" panel "$OUT/dll/now" "$(cygpath -m "$(mktemp -d "$OUT/panel.XXXXXX")")"
