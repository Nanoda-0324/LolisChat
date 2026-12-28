# compare.sh 和 deliver.sh 共用：编译台架、现在的工作区和要对照的旧提交。
# 结果都在 $OUT（不给就开一个临时文件夹）：dll/now 是工作区，dll/<提交> 是旧提交；编过的旧提交不再编。
set -u
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
REPO=$(cygpath -m "$PWD")
OUT=$(cygpath -m "${OUT:-$(mktemp -d)}"); mkdir -p "$OUT"
EXE="${EXE:-$REPO/tests/PluginRig/bin/Release/net8.0-windows/PluginRig.exe}"   # 台架正跑着、又要用改过的：另编一份，用 EXE 指过去

# 已经编好、要同时跑几套时：BUILT=1，跳过编译（几套同时编会互相占着文件）。
build() { # 旧提交……
  [ "${BUILT:-}" = 1 ] && return
  dotnet build "$REPO/tests/PluginRig" -c Release -v q -nologo | grep -E "error|warning" && exit 1
  dotnet build "$REPO/LolisChat.csproj" -c Release -v q -nologo -o "$OUT/dll/now" | grep -E "error|warning" && exit 1
  local c
  for c in $(printf '%s\n' "$@" | sort -u); do
    [ -f "$OUT/dll/$c/LolisChat.dll" ] && continue
    git worktree add --detach --force "$OUT/src/$c" "$c" >/dev/null 2>&1 || { echo "取不出 $c"; exit 1; }
    cp LolisChat.local.props "$OUT/src/$c/" 2>/dev/null
    dotnet build "$OUT/src/$c/LolisChat.csproj" -c Release -v q -nologo -o "$OUT/dll/$c" | grep -E "error" && exit 1
    git worktree remove --force "$OUT/src/$c"
  done
}
