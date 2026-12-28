#!/usr/bin/env bash
# 数值飘字对不对：摸她、喂她、收工、委托，头边画出来的是什么，VPet 原来那行还出不出（Git Bash 里跑，约四十秒，不花钱）
#   bash tests/PluginRig/floats.sh
#   LOLIS_RIG_SHOTS=文件夹：顺手存几张图
# 场景在 Floats.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
"$EXE" floats "$OUT/dll/now" "$(cygpath -m "$(mktemp -d "$OUT/floats.XXXXXX")")"
