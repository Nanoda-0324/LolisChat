#!/usr/bin/env bash
# 套餐和日程（Git Bash 里跑，几份一起，两分钟左右，不花钱）
#   套餐：没签先来问、他点头才去，签了的自己去、照套餐抽成（Schedule.cs）
#   日程：排好的到点去做、忙着就等；mod/pet 里那两样玩耍（Timetabled.cs）
#   日程问：没套餐的到点来问、VPet 的日程表开着就停（同一个文件）
#   日程说：写好的提醒照原话说、删了不说、没看见补卡片；日程排：在日历里真的点一遍，以前排的搬进来（TimetableRig.cs）
#   bash tests/PluginRig/schedule.sh [套餐] [日程] [日程问] [日程说] [日程排]
# 有一条不对就返回 1。
. "$(dirname "$0")/build.sh"
build
W=$(cygpath -m "$(mktemp -d "$OUT/schedule.XXXXXX")")
[ $# -gt 0 ] || set -- 套餐 日程 日程问 日程说 日程排
ok=0; pids=()
for p in "$@"; do PART=$p "$EXE" schedule "$OUT/dll/now" "$W/$p" > "$W/$p.txt" 2>&1 & pids+=($!); done
for pid in "${pids[@]}"; do wait "$pid" || ok=1; done
for p in "$@"; do echo "== $p"; cat "$W/$p.txt"; done
exit $ok
