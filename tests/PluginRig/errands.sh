#!/usr/bin/env bash
# 小助手办得对不对：没听过的网站查清楚、记进收藏、下次直接开；说「看看这个」请他框一块屏幕；开始菜单里的 Steam 游戏。真插件照剧本走一遍（Git Bash 里跑，约半分钟，不花钱）
#   bash tests/PluginRig/errands.sh
# 给了话就换成拿你自己的模型接口和搜索真说这几句，看她怎么答（花几次对话的钱；不会真打开东西，不碰你真的记忆和收藏）：
#   bash tests/PluginRig/errands.sh "帮我打开小破站" "对，就是它"
#   LOOK=某张图.png bash tests/PluginRig/errands.sh "这个报错什么意思"     他框的那块用这张图代替
#   bash tests/PluginRig/errands.sh "!!讨吃的 饿" "!!讨吃的 闷 2"        叫她自己来说一句（调试命令前面加两个叹号），听听语气
# 场景在 Errands.cs。照剧本走时有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
MODE=errands; [ $# -gt 0 ] && MODE=talk
WORK=$(cygpath -m "$(mktemp -d "$OUT/$MODE.XXXXXX")")
"$EXE" "$MODE" "$OUT/dll/now" "$WORK" "$@"; ok=$?
[ "$MODE" = talk ] && rm -rf "${WORK:?}/data/connections"   # 带过去的接口和密钥不留
exit $ok
