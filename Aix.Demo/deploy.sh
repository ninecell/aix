#!/usr/bin/env bash
# 将演示节点部署到 artifacts/demo/。用法：bash Aix.Demo/deploy.sh [debug|release]
# 之后: cd artifacts/demo && ./aix server start --name=demo
set -euo pipefail

conf="${1:-debug}"
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/.." && pwd)"
out="$root/artifacts/demo"
cli="$root/artifacts/bin/Aix.Cli/$conf"
app="$root/artifacts/bin/Aix.Demo/$conf"

for dir in "$cli" "$app"; do
    [ -d "$dir" ] || { echo "missing build output: $dir (run: dotnet build Aix.slnx)"; exit 1; }
done

# 在 Windows 上，终端的当前目录可能无法删除，但空目录仍可复用。
# 如果还有文件未删除，可能是演示节点仍在运行；此时应停止部署，以免混用两个版本。
rm -rf "$out" || true
# 清理成功后目录可能已不存在，不能让 find 因此中止部署。
left="$(find "$out" -type f 2>/dev/null | head -n 1 || true)"
if [ -n "$left" ]; then
    echo "cannot clean $out: $left is still in use (stop the running demo first)"
    exit 1
fi
mkdir -p "$out/libs" "$out/apps" "$out/conf"

# 保留 aix 和它的依赖文件之间的相对路径，以便从部署目录直接启动。
cp -r "$cli"/* "$out/"

# server 命令由 Aix.Hosting 提供。发布到 libs/ 时要一并带上 .NET 基础运行时未提供的依赖，
# 例如 Microsoft.Extensions.Logging，不能假定目标机器已安装其他共享框架。
dotnet publish "$root/Aix.Hosting/Aix.Hosting.csproj" -c "$conf" \
    -o "$out/libs" -v q --nologo

# aix 启动时从根目录解析依赖，不能删除那里的副本。
# 扫描时同名程序集即使内容相同也会报错，因此只删除 libs/ 中的重复文件。
for f in "$out"/*.dll; do
    [ -e "$f" ] || continue
    rm -f "$out/libs/$(basename "$f")"
done

# 演示程序集的依赖已在根目录或 libs/ 中，不能再复制到 apps/。
cp "$app/Aix.Demo.dll" "$out/apps/"

# 除了 demo.toml，编排方法还会加载 agent.toml 和 badstop.toml。
cp "$here"/conf/*.toml "$out/conf/"

echo "deployed to: $out"
echo "run: cd \"$out\" && ./aix server start --name=demo"
