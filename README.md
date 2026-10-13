# aix

game server kits —— ninecell 游戏服务端底层框架，基于 Proto.Actor 二次封装，对外不泄漏 `Proto.*` 类型。

> 仓库基础设施已就绪，项目结构规划中，规划文档见 [docs/structure.md](docs/structure.md)。目标框架 **.NET 10**。

## 依赖与构建

安装符合 `global.json` 的 .NET SDK 后：

```bash
dotnet restore Aix.slnx --locked-mode
dotnet build Aix.slnx --no-restore
dotnet test Aix.slnx --no-restore
```

`nuget.config` 只配置公网 nuget.org，用于**读取**第三方依赖。`Directory.Packages.props` 集中管理直接依赖版本，每个项目提交 `packages.lock.json`，固定直接和间接依赖。新增或升级包时，修改版本并运行 `dotnet restore Aix.slnx --force-evaluate`，检查并提交锁文件；平时用 `--locked-mode` 验证锁文件。

Aix **暂不向任何 NuGet 仓库发布包**。还原、构建和测试不需要 NuGet 写入权限，也不会上传 Aix 包。需要在别的项目中使用 Aix 时，引用 Aix 的源码项目。

## Proto.Actor

当前约定从 Proto.Actor 源码引用 `Proto.*` 项目；`Directory.Build.props` 的 `$(ProtoactorRoot)` 默认指向本仓库同级的 `protoactor` 目录，可以用 `-p:ProtoactorRoot=...` 覆盖。待 Aix.Core 加入实际引用时，以项目文件中的 `ProjectReference` 为准。Proto.Actor 源码自身的第三方依赖也通过 nuget.org 还原。

## 仓库基线

| 文件 | 作用 |
|---|---|
| `global.json` | 指定 .NET SDK 10.0.4xx（`latestFeature` 前滚） |
| `Aix.slnx` | 解决方案（.NET 10 XML 格式） |
| `Directory.Build.props` | 公共编译属性、版本策略、`$(ProtoactorRoot)` 与锁文件设置 |
| `Directory.Packages.props` | 中心包版本管理（CPM） |
| `nuget.config` | 从公网 nuget.org 还原依赖 |
| `*/packages.lock.json` | 各项目直接和间接依赖的锁文件 |

源码目录约定：`src/`（框架项目）、`tests/`（测试）。
