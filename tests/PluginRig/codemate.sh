#!/usr/bin/env bash
# 陪写代码对不对：「/项目」和小助手四种开关下各打开了什么；写够了停下手才说，他又动了手就不说（Git Bash 里跑，约一分钟，不花钱）
#   bash tests/PluginRig/codemate.sh
# 场景在 Codemate.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
"$EXE" codemate "$OUT/dll/now" "$(cygpath -m "$(mktemp -d "$OUT/codemate.XXXXXX")")"
