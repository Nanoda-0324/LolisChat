#!/usr/bin/env bash
# 旅行 DLC：路上她照常说话、不把旅行打断、出门回来记得对（Git Bash 里跑，一分钟，不花钱）
#   bash tests/PluginRig/travel.sh
#   DLC=…/mod/1004_DLC_TravelPet bash tests/PluginRig/travel.sh     另外用真 DLC 的接口和旅行画面试（自己买的那份，只读）
# 场景在 Travel.cs。有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/travel.XXXXXX")")
# 三种一起跑：装着 DLC、没装、装着可是它的接口坏了。后两种要和从来没有这个 DLC 一样
ok=0
for s in 没装 坏了; do NODLC=$s "$EXE" travel "$OUT/dll/now" "$W/$s" > "$W/$s.txt" 2>&1 & done
PART=游记 "$EXE" travel "$OUT/dll/now" "$W/游记" > "$W/游记.txt" 2>&1 &   # 游记补写、停用时段里手动试写和试说
"$EXE" travel "$OUT/dll/now" "$W/装着" || ok=1
wait
for s in 没装 坏了 游记; do echo "== $s"; cat "$W/$s.txt"; grep -q "^全部通过" "$W/$s.txt" || ok=1; done
exit $ok
