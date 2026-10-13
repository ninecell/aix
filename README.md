# aix

game server kits —— ninecell 游戏服务端底层框架，基于 [ninecell/protoactor](https://github.com/ninecell/protoactor)（Proto.Actor fork）二次封装，对外不泄漏 `Proto.*` 类型。

> 仓库基础设施已就绪，项目结构规划中，规划文档见 [docs/structure.md](docs/structure.md)。目标框架 **.NET 10**。

## 检出布局（重要）

项目要在内网开发维护：内网没有 NuGet 服务、连不上 GitHub，唯一通道是 GitLab 从 GitHub 镜像仓库。
因此编译需要的全部 NuGet 包以 `.nupkg` 文件形式放在 [ninecell/aix-packages](https://github.com/ninecell/aix-packages) 仓库里，随镜像进内网；
`nuget.config` 只认那个目录，没有任何网络源，**内外网用同一份配置、同一种方式构建**。

三个仓库必须检出为同级目录：

```
ninecell/
  aix/            本仓库
  protoactor/     Proto.Actor fork（源码引用，不发包）
  aix-packages/   .nupkg 包目录（feed/），aix 与 protoactor 的 nuget.config 都指向它
```

```bash
git clone https://github.com/ninecell/aix.git
git clone https://github.com/ninecell/protoactor.git
git clone https://github.com/ninecell/aix-packages.git
cd aix && dotnet build Aix.slnx          # restore 只读 ../aix-packages/feed，不碰网络
```

内网把三个地址换成 GitLab 镜像地址即可，其余完全相同。

## 仓库基线

| 文件 | 作用 |
|---|---|
| `global.json` | 锁定 .NET SDK 10.0.4xx（`latestFeature` 前滚）；内网安装的 SDK 要满足它 |
| `Aix.slnx` | 解决方案（.NET 10 默认的 XML 格式） |
| `Directory.Build.props` | 仓库级公共属性：net10.0、nullable、包元数据、MinVer 版本策略、`$(ProtoactorRoot)`、开启 `packages.lock.json` |
| `Directory.Packages.props` | 中心包版本管理（CPM），版本一律写死 |
| `nuget.config` | 唯一包源 `../aix-packages/feed`，无网络源，无回退目录 |
| `*/packages.lock.json` | 每个项目的依赖锁文件（直接 + 间接依赖的精确版本），随代码提交 |
| `tools/` | 离线包维护脚本（见下） |
| `.editorconfig` / `.gitattributes` | 代码风格与换行规范（`*.sh` 强制 LF） |

目录约定：`src/`（框架项目）、`tests/`（测试）。

## Proto.Actor 引用规则

`Proto.*` 一律走 fork 源码，不发布也不消费 `Proto.*` 包。aix 与 protoactor 检出为同级目录，通过仓库级属性 `$(ProtoactorRoot)`（默认 `../protoactor/`，可用 `-p:ProtoactorRoot=...` 覆盖）做项目引用：

```xml
<ProjectReference Include="$(ProtoactorRoot)src\Proto.Actor\Proto.Actor.csproj" />
<ProjectReference Include="$(ProtoactorRoot)src\Proto.Remote\Proto.Remote.csproj" />
```

`../aix-packages/feed` 里没有任何 `Proto.*` 包，手滑写了 `PackageReference Include="Proto.Actor"` 会在 restore 阶段直接失败。

## 依赖怎么加、怎么升级

日常开发不需要联网。只有**新增或升级包**时，在外网按下面流程走：

1. 在 `Directory.Packages.props` 登记版本（或改 protoactor fork 核心项目的依赖）。
2. 跑脚本（Git Bash / Linux 均可）：

   ```bash
   tools/update-packages.sh
   ```

   它用 `tools/nuget.online.config` 临时访问 nuget.org，把离线范围内所有项目需要的包拉到一个空缓存，
   整体替换 `../aix-packages/feed/`，刷新各项目的 `packages.lock.json`，最后自动跑一遍离线验证。
3. 提交两个仓库：aix（`packages.lock.json`）和 aix-packages（`feed/`、`PACKAGES.txt`）。`PACKAGES.txt` 的 diff 就是本次包的增删清单。

离线范围（哪些项目必须能从 feed 完整还原）定义在 `tools/offline-scope.sh`：aix 全部项目，加上 protoactor fork 的
`Proto.Actor`、`Proto.Remote`、`Proto.Cluster`、`Proto.OpenTelemetry` 及 `Proto.Actor.Tests`、`Proto.Remote.Tests`。
要为别的平台做 `dotnet publish`（如 linux-x64），在对应 `.csproj` 里声明 `<RuntimeIdentifiers>` 后再跑脚本，宿主/运行时包就会进 feed。

随时可以单独验证当前检出能否离线构建：

```bash
tools/verify-offline.sh     # 空缓存 + 只认 feed + 锁定模式还原 → 编译 → 测试
```

配置里没有网络源，这个脚本全程不可能访问网络，通过即等于内网能编。

## 版本策略

MinVer（git tag 驱动）：tag 形如 `1.0.100-aix.1`；未打 tag 时构建版本为 `0.0.0-aix.0`。

## 构建

```bash
dotnet build Aix.slnx
```

解决方案采用 .NET 10 默认的 XML 格式 `Aix.slnx`（VS 2026 / Rider 2024.3+ / dotnet CLI 均支持）。
