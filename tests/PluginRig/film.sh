#!/usr/bin/env bash
# 拍宣传片素材：照剧本跑真插件、真动画，把她和气泡一帧帧存成透明底的 png（Git Bash 里跑，屏幕上不出窗口，不花钱）
#   PACK=动作包文件夹 bash tests/PluginRig/film.sh 剧本.tsv 存到哪
# 剧本的写法和 days.sh 一样，时刻可以写到秒（14:00:03）。文件名是第几毫秒，剪的时候按时刻摆。第一次要合成原大的动画，慢几分钟，之后有缓存。
export FAST=1 LEAD="${LEAD:-0.1}" TAIL="${TAIL:-0.2}" FILM="$2" FILMCACHE="${FILMCACHE:-${OUT:-$TEMP/lolis-rig}/filmcache}"
exec bash "$(dirname "$0")/days.sh" "$1"
