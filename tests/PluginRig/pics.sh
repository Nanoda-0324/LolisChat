#!/usr/bin/env bash
# 聊天里的表情图对不对：只用解锁了的、隔几句给她挑、气泡和聊天页都有图、图没了只说话（Git Bash 里跑，约半分钟，不花钱）
#   bash tests/PluginRig/pics.sh
# 场景在 Pics.cs。有一条不对就返回 1。设 LOLIS_RIG_SHOTS=文件夹、VPET=VPet 文件夹：顺手用官方的图把气泡、聊天页存成 PNG。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/pics.XXXXXX")")
"$EXE" pics "$OUT/dll/now" "$W"
