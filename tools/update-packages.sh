#!/usr/bin/env bash
# 【只在外网跑】把离线范围内全部项目编译所需的 .nupkg 从 nuget.org 拉齐，整体替换 ../aix-packages/feed，
# 同时刷新 aix 各项目的 packages.lock.json，最后跑一遍离线验证。
#
# 什么时候跑：Directory.Packages.props 里新增/升级了包，或 protoactor fork 核心项目改了依赖之后。
# 跑完要提交两个仓库：aix（packages.lock.json）和 aix-packages（feed/、PACKAGES.txt）。
#
# 用法：tools/update-packages.sh          （SKIP_VERIFY=1 可跳过末尾的离线验证）
#
# 要为别的平台做 dotnet publish（例如 linux-x64）时，在对应 .csproj 里声明
# <RuntimeIdentifiers>linux-x64</RuntimeIdentifiers> 再跑本脚本，运行时/宿主包就会进 feed。
set -euo pipefail

source "$(dirname "${BASH_SOURCE[0]}")/offline-scope.sh"
ONLINE_CONFIG="$AIX_ROOT/tools/nuget.online.config"

[[ -d "$PROTOACTOR_ROOT" ]] || { echo "找不到 protoactor 检出目录：$PROTOACTOR_ROOT" >&2; exit 1; }
[[ -d "$AIX_PACKAGES" ]]    || { echo "找不到 aix-packages 检出目录：$AIX_PACKAGES" >&2; exit 1; }

# 用一个空的包缓存做 restore，缓存里落下什么就是编译需要的全部包（含目标框架引用包等隐式下载）
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
export NUGET_PACKAGES="$(winpath "$TMP")"

online_restore() {
  dotnet restore "$(winpath "$1")" --configfile "$(winpath "$ONLINE_CONFIG")" --force-evaluate
}

echo "==> 从 nuget.org 还原离线范围内的项目（临时缓存：$TMP）"
online_restore "$AIX_SOLUTION"
for p in "${PROTOACTOR_PROJECTS[@]}"; do online_restore "$PROTOACTOR_ROOT/$p"; done

echo "==> 整体替换 $FEED"
mkdir -p "$FEED"
find "$FEED" -maxdepth 1 -name '*.nupkg' -delete
find "$TMP" -name '*.nupkg' -exec cp {} "$FEED"/ \;
(cd "$FEED" && ls *.nupkg | sort) > "$AIX_PACKAGES/PACKAGES.txt"
echo "    共 $(wc -l < "$AIX_PACKAGES/PACKAGES.txt") 个包，$(du -sh "$FEED" | cut -f1)"

# 让本机各项目的 obj/ 回到正常的包缓存路径
unset NUGET_PACKAGES
dotnet restore "$(winpath "$AIX_SOLUTION")" >/dev/null
for p in "${PROTOACTOR_PROJECTS[@]}"; do dotnet restore "$(winpath "$PROTOACTOR_ROOT/$p")" >/dev/null; done

if [[ "${SKIP_VERIFY:-}" != "1" ]]; then
  "$AIX_ROOT/tools/verify-offline.sh"
fi

echo "==> 完成。待提交："
echo "    aix:          $(git -C "$AIX_ROOT" status --short -- '*packages.lock.json' | wc -l) 个锁文件有改动"
echo "    aix-packages: $(git -C "$AIX_PACKAGES" status --short 2>/dev/null | wc -l) 处改动（git diff PACKAGES.txt 可看包的增删）"
