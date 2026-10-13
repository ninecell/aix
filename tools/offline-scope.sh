#!/usr/bin/env bash
# 离线范围：../aix-packages/feed 里必须能让这些项目在没有任何网络源的情况下完成 restore。
# 被 update-packages.sh（生成 feed）和 verify-offline.sh（验证 feed）共同引用。
#
# 可用环境变量覆盖检出位置：PROTOACTOR_ROOT、AIX_PACKAGES（默认都是 aix 的同级目录）。

AIX_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROTOACTOR_ROOT="${PROTOACTOR_ROOT:-$AIX_ROOT/../protoactor}"
AIX_PACKAGES="${AIX_PACKAGES:-$AIX_ROOT/../aix-packages}"
FEED="$AIX_PACKAGES/feed"

# aix 自己：整个解决方案（开了 packages.lock.json，验证时用锁定模式）
AIX_SOLUTION="$AIX_ROOT/Aix.slnx"

# protoactor fork 里 aix 会引用、以及改 fork 时要跑的核心测试。
# 不纳入 Proto.Cluster.Tests / examples / benchmarks：它们拖着 Consul、MongoDB、Redis、云 SDK，
# 内网用不到；要在外网跑它们时加 --source https://api.nuget.org/v3/index.json 即可。
PROTOACTOR_PROJECTS=(
  "src/Proto.Actor/Proto.Actor.csproj"
  "src/Proto.Remote/Proto.Remote.csproj"
  "src/Proto.Cluster/Proto.Cluster.csproj"
  "src/Proto.OpenTelemetry/Proto.OpenTelemetry.csproj"
  "tests/Proto.Actor.Tests/Proto.Actor.Tests.csproj"
  "tests/Proto.Remote.Tests/Proto.Remote.Tests.csproj"
)

# Git Bash 下把 POSIX 路径转成 Windows 路径再交给 dotnet；Linux/macOS 原样返回
winpath() {
  if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else printf '%s' "$1"; fi
}
