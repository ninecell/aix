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

`nuget.config` 只配置公网 nuget.org，用于**读取**第三方依赖。`Directory.Packages.props` 集中管理直接依赖版本，每个项目提交锁文件（`<工程名>.packages.lock.json`，和工程文件放在一起），固定直接和间接依赖。新增或升级包时，修改版本并运行 `dotnet restore Aix.slnx --force-evaluate`，检查并提交锁文件；平时用 `--locked-mode` 验证锁文件（工程文件没变、obj 里留着上次还原的结果时它会直接跳过，要真的校验加 `--force`）。

Aix **暂不向任何 NuGet 仓库发布包**。还原、构建和测试不需要 NuGet 写入权限，也不会上传 Aix 包。需要在别的项目中使用 Aix 时，引用 Aix 的源码项目。

## Proto.Actor

`Proto.*` 将通过 nuget.org 官方包引用（当前尚无实际引用）；不维护本地源码 fork，将来确需修改 Proto.Actor 源码时再单独引入。

## 仓库基线

| 文件 | 作用 |
|---|---|
| `global.json` | 指定 .NET SDK 10.0.4xx（`latestFeature` 前滚） |
| `Aix.slnx` | 解决方案（.NET 10 XML 格式） |
| `Directory.Build.props` | 公共编译属性、版本策略与锁文件设置 |
| `Directory.Packages.props` | 中心包版本管理（CPM） |
| `nuget.config` | 从公网 nuget.org 还原依赖 |
| `**/packages.lock.json`、`**/*.packages.lock.json` | 各项目直接和间接依赖的锁文件（文件名带工程名，和工程文件放在一起） |

源码目录约定：每个包一个顶层目录，工程文件直接放在包目录下，源码分在 `src/`（主工程）、`tests/`（测试工程）。
