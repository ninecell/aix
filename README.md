# loshu

game server kits —— ninecell 游戏服务端底层框架，基于 [ninecell/protoactor](https://github.com/ninecell/protoactor)（Proto.Actor fork）二次封装，对外不泄漏 `Proto.*` 类型。

> 仓库基础设施已就绪，项目结构规划中，规划文档见 [docs/structure.md](docs/structure.md)。目标框架 **.NET 10**。

## 仓库基线

| 文件 | 作用 |
|---|---|
| `global.json` | 锁定 .NET SDK 10.0.4xx（`latestFeature` 前滚） |
| `Loshu.slnx` | 解决方案（.NET 10 默认的 XML 格式） |
| `Directory.Build.props` | 仓库级公共属性：net10.0、nullable、包元数据、MinVer 版本策略、`$(ProtoactorRoot)` |
| `Directory.Packages.props` | 中心包版本管理（CPM） |
| `nuget.config` | 包源 + `packageSourceMapping` 来源映射（见下） |
| `.editorconfig` / `.gitattributes` | 代码风格与换行规范 |

目录约定：`src/`（框架项目）、`tests/`（测试）。

## Proto.Actor 引用规则（重要）

`Proto.*` 一律来自 **ninecell fork**，绝不解析 nuget.org 上的官方包：

1. **本地开发（默认走法）**：loshu 与 protoactor fork 检出为同级目录，通过仓库级属性 `$(ProtoactorRoot)`（默认 `../protoactor/`，可用 `-p:ProtoactorRoot=...` 覆盖）做项目引用：

   ```xml
   <ProjectReference Include="$(ProtoactorRoot)src\Proto.Actor\Proto.Actor.csproj" />
   <ProjectReference Include="$(ProtoactorRoot)src\Proto.Remote\Proto.Remote.csproj" />
   ```

2. **包引用（fork 包发布到 GitHub Packages 后）**：在 `Directory.Packages.props` 的 Proto.* 区块登记版本后按 CPM 引用。`nuget.config` 的 `packageSourceMapping` 已强制 `Proto.*`、`Loshu.*` 只从 `ninecell` 源解析、其余包只从 nuget.org 解析——即使手滑写了 `PackageReference Include="Proto.Actor"`，也只会向 ninecell 源要（拉不到官方包），问题会在 restore 阶段直接暴露。

### GitHub Packages 认证（包方式需要）

ninecell 私有源需要 PAT（至少 `read:packages`），凭据存本机用户级 NuGet.Config：

```bash
dotnet nuget add source https://nuget.pkg.github.com/ninecell/index.json \
  --name ninecell --username <GitHub用户名> --password <PAT> \
  --store-password-in-clear-text --configfile "%APPDATA%\NuGet\NuGet.Config"
```

本地走 ProjectReference 方式时不涉及该源，无需配置。

## 版本策略

MinVer（git tag 驱动）：tag 形如 `1.0.100-loshu.1`；未打 tag 时构建版本为 `0.0.0-loshu.0`。

## 构建

```bash
dotnet build Loshu.slnx
```

解决方案采用 .NET 10 默认的 XML 格式 `Loshu.slnx`（VS 2026 / Rider 2024.3+ / dotnet CLI 均支持）。
