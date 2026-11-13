#!/usr/bin/env bash
# 组装 demo 运行树到 artifacts/demo/。用法: bash Aix.Demo/deploy.sh [debug|release]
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

# 终端自己站在运行树里再跑部署时, Windows 会占住目录节点删不掉(rm 清空内容后在节点上报错)。
# 这种情况只剩空目录, 复用这些目录继续铺新树即可; 要是还有文件没删掉(多半是 demo 还在跑, 日志文件被它占着), 就停下
rm -rf "$out" || true
# 目录不存在时 find 会失败, 不加 || true 的话 set -e 会让脚本在这一行直接退出
left="$(find "$out" -type f 2>/dev/null | head -n 1 || true)"
if [ -n "$left" ]; then
    echo "cannot clean $out: $left is still in use (stop the running demo first)"
    exit 1
fi
mkdir -p "$out/libs" "$out/apps" "$out/conf"

# 根上放通用宿主: aix.exe + 它自己的依赖(deps.json 等), 运行时从这里起
cp -r "$cli"/* "$out/"

# libs 放框架件: server 命令住在 Aix.Hosting.dll, 连带 Conf/Logging/Core/Proto.Actor 一串。
# 框架依赖发布即可: 机器只需 .NET 基础运行时(runtimeconfig 只声明 NETCore.App),
# Microsoft.Extensions.* 这些 NuGet 件随树走, 不依赖 ASP.NET 共享框架(Proto.Remote/Cluster
# 摘除后 Grpc.AspNetCore 不再进引用链——它会让 SDK 把 M.E.* 当框架件不拷进树, 进程却没声明该框架)
dotnet publish "$root/Aix.Hosting/src/Aix.Hosting.csproj" -c "$conf" \
    -o "$out/libs" -v q --nologo

# apps 只放 demo 自己的 dll——它的依赖全在 libs, 装载管线会把引用路由过去;
# 多拷一个依赖 dll 进 apps, 扫描去重就分不清该用哪份了
cp "$app/Aix.Demo.dll" "$out/apps/"
cp "$app/Aix.Demo.pdb" "$out/apps/" 2>/dev/null || true

# conf 下的 toml 全部跟走: demo.toml 之外还有编排器 .Config 桶附带的配置文件(如 agent.toml)
cp "$here"/conf/*.toml "$out/conf/"

# manifest 终形: [libs](可空, 冷件分捆) + [apps](键=节点类型)两顶层段, 见 Aix.Hosting/manifest.toml。
# demo 只有业务 dll, 框架件宿主进程自己带着, [libs] 留空。
# 路径要绝对路径, 装载管线不展开变量, 按实际部署位置现写。
# TOML 字符串里反斜杠是转义符, 统一写成正斜杠(Windows 一样认); pwd -W 出 D:/ 型路径
apppath="$(cd "$out/apps" && pwd -W 2>/dev/null || pwd)"
apppath="${apppath//\\//}"
printf '[apps]\ndemo = ["%s/Aix.Demo.dll"]\n' "$apppath" > "$out/manifest.toml"

echo "deployed to: $out"
echo "run: cd \"$out\" && ./aix server start --name=demo"
