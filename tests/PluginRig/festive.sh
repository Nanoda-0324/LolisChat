#!/usr/bin/env bash
# 日历对不对：过节祝贺一句、面板顶上摆照片、日历一栏；12-31 晚上不睡、她倒数、零点喊新年快乐、放小烟花、过几分钟给小纸条、他走开了去睡、没赶上的白天补、没接模型的用现成的（Git Bash 里跑，约一分半钟，不花钱）
#   bash tests/PluginRig/festive.sh [圣诞 到手 补说 改口 不提 关铺 补说入睡 跨年 中途接管 试看收尾 晚回来 走开 烟花 收起卡片 零点动作 零点不做 没模型 没写成 没开机 没开机没模型 委托回拨 委托末拍 委托约定 委托报喜 回顾]
# 场景在 Festive.cs。有一条不对就返回 1。设 LOLIS_RIG_SHOTS=文件夹：顺手把倒数的卡片和日历一栏存成 PNG。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/festive.XXXXXX")")
[ $# -gt 0 ] || set -- 圣诞 到手 补说 改口 不提 关铺 补说入睡 跨年 中途接管 试看收尾 晚回来 走开 烟花 收起卡片 零点动作 零点不做 没模型 没写成 没开机 没开机没模型 委托回拨 委托末拍 委托约定 委托报喜 回顾
n=0; ok=0; pids=()
for p in "$@"; do n=$((n+1)); PART=$p "$EXE" festive "$OUT/dll/now" "$W/$n" > "$W/$n.txt" 2>&1 & pids+=($!); done
for i in "${!pids[@]}"; do wait "${pids[$i]}" || ok=1; done
n=0; for p in "$@"; do n=$((n+1)); echo "== $p"; cat "$W/$n.txt"; done
exit $ok
