#!/usr/bin/env bash
# 姿势接得对不对：真的 VPet 主控件放在屏幕外面，看坐着答、听他打字、说梦话、举牌子一段段播了什么；没装动作包时和以前一样（Git Bash 里跑，约一分钟，不花钱）
#   bash tests/PluginRig/pose.sh [坐 听 睡 举 说 低落 伸手 待 起 事 页 试 饿 想 忙 应 账 没装]
#   bash tests/PluginRig/pose.sh 规矩                         设置「动作」页上的每一条，照真的触发走几遍，看她做的是不是写的那几样
#   PACK=动作包文件夹 VPET=VPet文件夹 bash … 真规矩            同上，换成真的动画，再盯着她躺下前的每一格（A～C）（十三份同时跑，约两分钟）
#   PACK=动作包文件夹 VPET=VPet文件夹 bash … 真库              动作库列得齐不齐，每一个都点一遍（约一分钟，头一回要先拼图，多一两分钟）
#   PACK=动作包文件夹 VPET=VPet文件夹 bash … 真原画            从 VPet 自带的画里挑出来的每一段（OfficialCuts）各放一遍（三份同时跑，约一分钟）；截图同下
#   PACK=动作包文件夹 bash tests/PluginRig/pose.sh 真包      拿真的动作包，让她低落、开心、平常着把每一套各放一遍（拆成几份同时跑，约一分半）；截图在每份最后一行写的文件夹里
# 场景在 PoseRig.cs、PoseRules.cs、PoseHand.cs、PoseStay.cs、PoseCue.cs、PoseActs.cs、PoseBusy.cs、PoseNeeds.cs、PoseCuts.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/pose.XXXXXX")")
[ $# -gt 0 ] || set -- 坐 听 睡 举 说 低落 伸手 待 起 事 页 试 饿 想 忙 应 账 没装
[ "$*" = 规矩 ] && set -- 规矩{0..9}
[ "$*" = 真规矩 ] && set -- 真规矩{0..9} 真规矩{A..C}
[ "$*" = 真原画 ] && set -- 真原画0 真原画1 真原画2
[ "$*" = 真包 ] && set -- 真包1 真包2 真包3 真包4 真包5 真包6 真包7
n=0; ok=0; pids=()
for p in "$@"; do n=$((n+1)); PART=$p "$EXE" pose "$OUT/dll/now" "$W/$n" > "$W/$n.txt" 2>&1 & pids+=($!); done
for i in "${!pids[@]}"; do wait "${pids[$i]}" || ok=1; done
n=0; for p in "$@"; do n=$((n+1)); echo "== $p"; cat "$W/$n.txt"; done
exit $ok
