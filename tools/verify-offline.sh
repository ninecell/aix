#!/usr/bin/env bash
# 模拟内网：用一个空的包缓存、只认 ../aix-packages/feed 的仓库配置（没有任何网络源），
# 以锁定模式还原 aix，再还原 protoactor fork 的离线范围项目，然后编译并跑 aix 的测试。
# 配置里没有网络源，所以全程不可能访问网络——通过即证明这套检出在内网也能编。
#
# 用法：tools/verify-offline.sh   （内外网都可以跑；update-packages.sh 末尾会自动跑）
set -euo pipefail

source "$(dirname "${BASH_SOURCE[0]}")/offline-scope.sh"

TMP="$(mktemp -d)"
cleanup() {
  rm -rf "$TMP"
  # 把各项目 obj/ 里的包路径恢复成正常的包缓存，避免 IDE 下一次构建指向已删除的临时目录
  unset NUGET_PACKAGES
  dotnet restore "$(winpath "$AIX_SOLUTION")" >/dev/null 2>&1 || true
  if [[ -d "$PROTOACTOR_ROOT" ]]; then
    for p in "${PROTOACTOR_PROJECTS[@]}"; do dotnet restore "$(winpath "$PROTOACTOR_ROOT/$p")" >/dev/null 2>&1 || true; done
  fi
}
trap cleanup EXIT
export NUGET_PACKAGES="$(winpath "$TMP")"

echo "==> [1/4] aix 锁定模式还原（空缓存，只认 feed）"
dotnet restore "$(winpath "$AIX_SOLUTION")" --locked-mode

echo "==> [2/4] protoactor fork 离线范围项目还原（空缓存，只认 feed）"
if [[ -d "$PROTOACTOR_ROOT" ]]; then
  for p in "${PROTOACTOR_PROJECTS[@]}"; do dotnet restore "$(winpath "$PROTOACTOR_ROOT/$p")"; done
else
  echo "    未检出 protoactor（$PROTOACTOR_ROOT），跳过"
fi

echo "==> [3/4] 编译 aix"
dotnet build "$(winpath "$AIX_SOLUTION")" --no-restore

echo "==> [4/4] 测试 aix"
dotnet test "$(winpath "$AIX_SOLUTION")" --no-build

echo "==> 离线验证通过"
