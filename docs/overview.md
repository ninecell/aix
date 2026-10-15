# aix 框架总览（Top Overview）

> 状态：**汇总稿**（2026-10-08），依据 `docs/structure.md`（结构规划讨论稿）、`AGENTS.md`、
> `README.md`、`docs/xis.md` 及历次设计讨论整理。本文只画全局：生态全景、仓库分层、包结构、
> 运行时模型、配置体系、工程基线、路线图；推导过程与完整细节见下表专文，**冲突时以专文为准**。
>
> | 专文 | 内容 |
> |---|---|
> | [README.md](../README.md) | 仓库入口：构建、NuGet 还原、Proto.Actor 引用约定 |
> | [AGENTS.md](../AGENTS.md) | 协作准则与硬性边界（防腐层、Proto.* 走 NuGet 官方包、源码结构、代码规范） |
> | [docs/structure.md](structure.md) | 结构规划详案：设计原则、拆包判据、XIS 模块对位、决定记录、待拍板 |
> | [docs/principles.md](principles.md) | 设计核心原则（需求评估检查单）：单一职责、通用与业务分离、依赖方向单向、抽象与实现分离、不变沉框架可变沉业务 |
> | [xis.md](xis.md) | 旧 XIS（skynet/Lua）框架结构与配置格式的参照材料 |

## 1. 定位

**aix** 是 ninecell 游戏服务端底层框架：基于 Proto.Actor 二次封装的
actor 模型框架，**对外只暴露 `Aix.*` 抽象，绝不泄漏 `Proto.*` 类型**（防腐层），
替代原 XIS（skynet/Lua）体系。

- 服务对象：各游戏服项目，目前通过源码项目引用 `Aix.*`；
- 技术底座：.NET 10 · C# latest · Proto.Actor（nuget.org 官方包）；
- NuGet 用于还原第三方依赖；Aix 暂不向任何 NuGet 仓库发布包。

## 2. 生态全景：三层架构

```
游戏层    各游戏服项目                              ProjectReference Aix.*
   ↑ 项目引用
框架层    aix monorepo（本仓）                       防腐层：包装 Proto.Actor
   ↑ NuGet（nuget.org 官方包）
基础层    Proto.Actor                               官方包直接引用，不维护 fork
```

第三方包直接从 nuget.org 还原；Aix 不发 NuGet 包。各项目提交锁文件，源码项目通过 `ProjectReference` 组合。

| 层 | 仓库 | 职责与约束 |
|---|---|---|
| 基础层 | Proto.Actor 官方包（nuget.org） | 直接引用官方版本，不维护 fork；确需修改上游源码时再单独引入 fork 并记录差异 |
| 框架层 | `aix`（本仓，monorepo） | 防腐与增值层：`Aix.*` 项目，对外 API 不泄漏 `Proto.*`；单 solution（Aix.slnx），版本 MinVer（tag 形如 `1.0.100-aix.1`）；暂不发布 NuGet 包 |
| 游戏层 | 各游戏服项目 | 引用 `Aix.*` 源码项目，业务代码不直接使用 `Proto.*` |

**`Proto.*` 引用约定：** 从 nuget.org 引用官方包，不维护源码 fork；对外 API 不泄漏 `Proto.*` 类型（防腐层约束见上）。

## 3. aix 内部分层（L0–L3）

依赖方向严格单向 **L0 ← L1 ← L2 ← L3**（箭头表示"被依赖"）；防腐边界在抽象包内部，
任何对外 API 不得出现 `Proto.*` 类型。

```
L3 组装      Aix.Hosting（宿主 Aix.Node + Aix.Boot + csx 加载校验） · Aix.Cli（脚手架）
   ↑
L2 组件      Cluster(.Seed/.Kubernetes) · Timer · Telemetry · Ranks
             Entities(.Sqlite/.MySql) · Data(.MySql/.Sqlite)
             Caching(.Redis) · Gateway(.Kcp)                ← 接口实现分离主要发生地
   ↑
L1 防腐核心  Aix.Core（service/message 抽象，包装 Proto.Actor；中间件挂钩）
   ↑
L0 纯净库    Guid · Config ✅ · Logging ✅ · Datasheet · Ranker · Protocol(.Protobuf/.MemoryPack)
             （不依赖 Proto.* 与 Aix.*，客户端可共用）      ← 全仓库 net10.0 单目标
   ↑
             .NET 10 BCL
```

### 包全景与状态

| 层 | 包 | 一句话职责 | 状态 |
|---|---|---|---|
| L0 | **Aix.Config** | 配置树：TOML 装载、`${VAR}` 插值、路径级读写、类型绑定；COW 并发安全 | **已落地** |
| L0 | **Aix.Logging** | 日志：ILogger 短名方法 Trace/Debug/Info/Warn/Error/Fatal；Serilog 实现控制台/文件输出，每路一个写入线程，队列满时等待、不丢日志 | **已落地** |
| L0 | Aix.Guid | 分布式唯一 ID | 规划 |
| L0 | Aix.Datasheet | 数值表加载/校验/热更 | 规划 |
| L0 | Aix.Ranker | 跳表排行结构 | 规划 |
| L0 | Aix.Protocol / .Protobuf / .MemoryPack | 序列化/消息抽象与实现（客户端可共用） | 规划 |
| L1 | Aix.Core | service/message 抽象，包装 Proto.Actor；防腐边界所在地 | 骨架已落地（工程、Proto.* 1.8.0 依赖、锁文件，尚无代码）；里程碑 3 进行中 |
| L2 | Aix.Cluster / .Seed / .Kubernetes | membership、节点信息、grain RPC（包装 Proto.Cluster） | 规划 |
| L2 | Aix.Timer | 定时/调度组件 | 规划 |
| L2 | Aix.Telemetry | OTel 默认配置 + 消息耗时统计 | 规划 |
| L2 | Aix.Ranks | 排行榜服务（Core + Ranker） | 规划 |
| L2 | Aix.Entities / .Sqlite / .MySql | 实体缓存/自动存盘/BINLOG/恢复（ems） | 规划（核心自建价值） |
| L2 | Aix.Data / .MySql / .Sqlite | DB 访问抽象 + 轻映射 | 规划 |
| L2 | Aix.Caching / .Redis | 缓存抽象 + Redis 实现 | 规划 |
| L2 | Aix.Gateway / .Kcp | 客户端网关：会话/认证/路由 + 传输（内置 ws 默认实现） | 规划 |
| L3 | Aix.Hosting | 通用宿主 + 启停流程 + bootstrap.csx 加载与构建期校验 + http 端口 | 规划 |
| L3 | Aix.Cli | 脚手架（dotnet tool / dotnet new 模板）；包管理由 NuGet 体系原生替代 | 规划 |

拆包判据（何时必须拆实现包）与 XIS 模块逐项对位见 [structure.md](structure.md)。
XIS 对位速记：`ENGINE/core→Aix.Core`、`booter+server→Aix.Hosting`、`node+REGISTRY→Aix.Cluster`、
`eps/rpc→消失`（grain 接口 + CodeGen 即 RPC 代理）、`ems→Aix.Entities`、`gateway→Aix.Gateway`、
`kcp→Aix.Gateway.Kcp`、`database/orm→Aix.Data`、`REDIS→Aix.Caching`、
`xtd/lcs/aop/mindb→裁剪`（BCL / 无 VM 隔离问题 / actor middleware 覆盖）。

## 4. 运行时架构：服务模型与编排

**架构原则：不变沉框架，可变沉业务。** 启动/编排加载/停止等不变流程沉淀于 `Aix.Hosting`（Aix.Boot）；
服务集合与顺序等可变项下放业务 bootstrap。

### 两层概念：Service 与 Entity

skynet 中一切皆 service；aix 在 Proto.Actor 上显式分两层：

| | Service（服务层） | Entity（实体层） |
|---|---|---|
| 数量 | 每进程单例，或 manager 拉起的多例 | 海量实例（player、room…） |
| 生命周期 | 四阶段 init/start/stop/shutdown，参与编排 | 出生/消亡（actor 原生） |
| 寻址 | 服务名字符串，进程内注册 / 跨节点发现 | 实体 ID（cluster identity） |

服务即 actor（与 XIS 同构）：名字注册、消息串行；IO 密集服务入口串行、内部自开并发。
服务层 API 已定型：**attribute + static 无基类**；实体层路由风格待拍板（见 §8）。

### 四阶段生命周期与启动计划

```
启动                                    停止（反序）
───                                    ───
1 mode 服务集（--mode 选定 Modes 表）    全量 stop       串行 · 逆拓扑序 · 逐个 await
2 depends 闭包 + 拓扑排序               全量 shutdown   并发广播 · WhenAll 可等待
  （成环启动即报错，替代 XIS 权重排序）
3 全量 init   串行 · 拓扑序 · 逐个 await
  全量 start  并发广播 · WhenAll 可等待
→ 常驻运行
```

Call/Send 不对称语义沿用 XIS 并增强：init/stop 串行等待（顺序与完成性都重要——依赖数据就绪、
落盘逐级收尾）；start/shutdown 用 WhenAll，广播依旧并发但**可等待、异常可见**。

```csharp
[Service("game.Agent", DependsOn = "database.Manager", Auto = true)]
public static partial class AgentService
{
    [Init]     static Task Init(IServiceContext ctx)       => ...;
    [Start]    static Task Start(IServiceContext ctx)     => ...;
    [Stop]     static Task Stop(IServiceContext ctx)      => ...;
    [Shutdown] static Task Shutdown(IServiceContext ctx)  => ...;
}
```

编排语义要点：`Modes[mode]` 列入即启动；`Auto` 与列表正交（框架直启 vs manager 拉起，
recover 等模式可条目级翻转）；`Depends` 条目级覆盖为**替换**语义；服务名 = 字符串全局标识。

### bootstrap：csx 形态与部署模型

部署模型与 XIS/skynet 同构：**通用宿主 `Aix.Node.exe` + 全量服务 `Game.dll` + 每节点一份
`bootstrap.csx`**；无每节点 csproj，开新节点 = 拷贝产物 + 换文件 + 换 `--mode`。

```
节点部署产物
├─ Aix.Node.exe     通用宿主（不变 · 框架提供）
├─ Game.dll         全量服务程序集（不变 · 业务侧）
├─ bootstrap.csx    本节点编排（变 · 整个文件是一个表达式，宿主求值取值作编排对象）
└─ node.toml        本节点运维配置（变 · ops/装服工具生成）
```

```csx
// nodes/game/bootstrap.csx —— 无类、无方法、无 Boot 调用；命名空间由宿主预导入
new AixBootstrap
{
    Components =
    {
        Common.Ems with { Persist = new() { Interval = 5 } },    // 组织基线 + 本节点微调
        new DatabaseOptions(),
        When(Mode.Is(Run), new RpcOptions(), new TlogOptions()),
    },
    Modes =
    {
        [Run]     = ["game.Agent", "game.Alliance"],
        [Recover] = [new("game.Recover")   { Auto = true },
                     new("binlog.Service") { Auto = true }],
    },
}
```

关键规则：Components 与 Modes 正交（组件条目只写配置，不注册不启动服务）；组件默认配置长在
options record 属性上、随包发布；同名组件重复声明启动期报错（不沿用 XIS last-wins）；
**构建期校验是 csx 方案成立的前提**（build target 用与运行时相同的引用只编译不执行所有 csx，
错误 fail build），可选运行时哈希比对。接受的代价：携带 Roslyn 脚本引擎、csx 补全弱于 .cs、
启动多一次毫秒级编译。

## 5. 配置体系

`node.toml`（运维层）与 `bootstrap.csx`（业务层）按**信任边界分离**：ops/装服工具生成的文件
不给代码执行能力。运行时 `Config` 配置树一棵（文件装载与程序写入共用），服务 init 阶段读取：

```
node.toml（TOML 纯数据；${VAR} 插值：--var → 环境变量，:- 默认、$$ 转义，密钥不落盘）
   │ Load 装载
   ▼
bootstrap.csx 的 Set 路径级覆盖（只覆盖显式写出的键；对象分解按键合并）
   │
   ▼
Bind<T>() 类型绑定（未写出的键由类型默认值兜底）
   任意层：未知段/键、类型不匹配 → 启动期拒启（fail-fast）
```

选型：解析库 Tomlyn 2.x（v1 起 `TOML.Parse` 已移除）；不采用 MS.Extensions.Configuration，
级联语义自持；测试栈 xunit；配置段名 `[ConfigSection]` 特性优先、否则类型名去 Options 后缀小写。

**Aix.Config（L0 首包，已落地）**：`Config` 一棵树，`Load` 装载即得（无需预注册类型），
`Get/TryGet(path)` 路径读、`Set(path, value)` / `Set<T>(obj)` 路径写、`Bind<T>()` 类型绑定；
COW 并发安全——读无锁直读，写克隆路径原子换根；为低频更新设计。解析库自带基准
（零依赖计时 + GC 分配统计，BenchmarkDotNet 交叉校验），数据记录于包内 `benchmarks/results.md`。

## 6. 工程基线

| 项 | 约定 |
|---|---|
| TFM / 语言 | 全仓库单目标 net10.0（netstandard 多目标搁置，客户端形态明确时重议）；LangVersion latest；nullable |
| SDK | `global.json` 锁 10.0.4xx，`latestFeature` 前滚 |
| Solution | `Aix.slnx`（.NET 10 XML 格式），按包名建解决方案文件夹（`/Aix.Config/`） |
| 包管理 | CPM：版本只登记在根 `Directory.Packages.props` |
| 版本 | MinVer 从 git tag 推导：`1.0.100-aix.1`；未打 tag 为 `0.0.0-aix.0` |
| 包源 | `nuget.config` 从公网 nuget.org 还原第三方依赖；每项目提交 `packages.lock.json`，日常使用 locked mode，还原依赖不涉及发包 |
| 源码结构 | **每包自含**：顶层 `Aix.<Package>/{src, tests}`（+ 可选 `benchmarks/`，零依赖仅开发用）；不设仓库级 src/tests 平铺；跨包集成测试放顶层独立目录 |
| 硬性边界 | ① 对外 API 不泄漏 `Proto.*` ② `Proto.*` 走 NuGet 官方包 ③ 仓库级基线不在项目文件重复 ④ 未经要求不 commit/push、不擅引新依赖 ⑤ 每包自含布局 |
| 代码规范 | 单一职责；性能与优雅第一考量（热路径避免分配/LINQ、异步禁同步阻塞）；注释 XML 必填、文风口语化、自洽不引旧框架对照；框架层输出全英文；**禁止临时兼容方案**，两难须抛出沟通 |

## 7. 路线图与现状

| # | 里程碑 | 状态 |
|---|---|---|
| 1 | 仓库基线（net10.0 / CPM / MinVer / slnx / 包源映射） | ✅ 完成 |
| 2 | Aix.Config 首个项目落地，验证还原、构建和测试 | ✅ 完成 |
| 3 | **Aix.Core 定型**：防腐 API + 服务模型（`[Service]`、四阶段、编排抽象）——最难改的决定 | ⬅ 进行中（工程骨架已落地） |
| 4 | Aix.Hosting：Aix.Boot 启停流程、通用宿主 Aix.Node、csx 加载与构建期校验 | |
| 5 | Cluster：membership、节点信息、grain RPC，跑通最小多节点 | |
| 6 | Protocol + Gateway：打通客户端接入闭环 | |
| 7 | Entities + Data：打通存盘闭环 | |
| 8 | Ranking / Datasheet / Guid：随上层需求落地 | |
| 9 | Aix.Cli：收尾 | |

## 8. 待拍板与遗留事项

待拍板（阻塞对应里程碑，详论见 structure.md「待拍板」）：

1. **包粒度折中**：首发约 15~18 个包；抽象包是否允许携带零依赖默认实现（如 Gateway 内置 ws）。
2. **实体层消息路由 API 风格**（服务层已定型 attribute + static）：A. XIS 风格基类 + attribute 路由；
   B. 纯函数式轻封装；C. 函数式骨架 + source generator 路由（**倾向**，首版手写分发）。
3. **序列化基线**：Google.Protobuf（**倾向**，唯一基线）vs MemoryPack。
4. **DB 访问**：Dapper/MySqlConnector 手写轻映射（**倾向**，性能第一）vs EF Core。
5. **ems 路线**：参考 Proto.Persistence 接口、实现自建（**倾向**，游戏语义与事件溯源差异大）
   vs 基于其 provider 扩展。

遗留事项：

- GitHub 远程仓库名与仓内元数据（`RepositoryUrl = github.com/ninecell/aix`）的一致性待确认；
- aix 中文名未定；
- 客户端形态未定，期间 L0 写作保持"少用 net10-only API"软约束，将来补多目标时降低审计成本。
