#!/usr/bin/env bash
# 试一份画画提示词：用你自己的生图接口真出几张（Git Bash 里跑；花出图的钱，一张一次，失败不重试；不算她画的）
#   DRY=1 bash tests/PluginRig/paint.sh 模板.txt "题材" "又一个题材"     先看最后发出去的提示词，不出图、不花钱
#   bash tests/PluginRig/paint.sh 模板.txt "题材" "又一个题材"
#   对话在用的那家不能出图时，前面再加 AT=域名（要在你的模型档案里），不改你的设置
# 模板里能写 {idea} {name} {season} {time}。图存在最后几行写的地方。
. "$(dirname "$0")/build.sh"
build
WORK=$(cygpath -m "$(mktemp -d "$OUT/paint.XXXXXX")")
"$EXE" paint "$OUT/dll/now" "$WORK" "$@"; ok=$?
rm -rf "${WORK:?}/data/connections"   # 带过去的接口和密钥不留
exit $ok
