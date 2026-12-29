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
> | [docs/memorypack-vs-protobuf/README.md](memorypack-vs-protobuf/README.md) | 协议格式实测备查：MemoryPack / Google.Protobuf / protobuf-net / sproto 的体积、速度、稳定性、版本兼容对比数据（第 8 节"序列化基线"的数据依据），含复现步骤 |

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
L3 组装      Aix.Hosting（通用宿主 + 启动流程 + 编排 + 管理口） · Aix.Cli（脚手架）
   ↑
L2 组件      Cluster(.Seed/.Kubernetes) · Timer · Telemetry · Ranks
             Entities(.Sqlite/.MySql) · Data(.MySql/.Sqlite)
             Caching(.Redis) · Gateway(.Kcp)                ← 接口实现分离主要发生地
   ↑
L1 防腐核心  Aix.Core（service/message 抽象，包装 Proto.Actor；中间件挂钩）
   ↑
L0 纯净库    Guid · Config ✅ · Logging ✅ · Serilog ✅ · Datasheet · Ranker · Protocol(.Protobuf/.MemoryPack)
             （不依赖 Proto.* 与 Aix.*，L0 之间可有依赖；客户端可共用）      ← 全仓库 net10.0 单目标
   ↑
             .NET 10 BCL
```

### 包全景与状态

| 层 | 包 | 一句话职责 | 状态 |
|---|---|---|---|
| L0 | **Aix.Conf** | 配置树：TOML 装载、`${VAR}` 插值、路径级读写、类型绑定；COW 并发安全 | **已落地** |
| L0 | **Aix.Logging** | 日志：ILogger 短名方法 Debug/Info/Warn/Error、级别闸门与模板统计、内置控制台输出，外部输出实例作为参数传给 `Logger.Config`（Serilog 文件/异步输出在 Aix.Serilog） | **已落地** |
| L0 | **Aix.Serilog** | 日志的 Serilog 输出实现：控制台/滚动文件各一条异步队列、按天或按大小换文件；只依赖 Aix.Logging，由 Aix.Hosting 启动时传给 `Logger.Config` | **已落地** |
| L0 | Aix.Guid | 分布式唯一 ID | 规划 |
| L0 | Aix.Datasheet | 数值表加载/校验/热更 | 规划 |
| L0 | Aix.Ranker | 跳表排行结构 | 规划 |
| L0 | Aix.Protocol / .Protobuf / .MemoryPack | 序列化/消息抽象与实现（客户端可共用） | 规划 |
| L1 | Aix.Core | service/message 抽象，包装 Proto.Actor；防腐边界所在地 | 里程碑 3 进行中（服务登记/New/名册、Messaging 已落地） |
| L2 | Aix.Cluster / .Seed / .Kubernetes | membership、节点信息、grain RPC（包装 Proto.Cluster） | 规划 |
| L2 | Aix.Timer | 定时/调度组件 | 规划 |
| L2 | Aix.Telemetry | OTel 默认配置 + 消息耗时统计 | 规划 |
| L2 | Aix.Ranks | 排行榜服务（Core + Ranker） | 规划 |
| L2 | Aix.Entities / .Sqlite / .MySql | 实体缓存/自动存盘/BINLOG/恢复（ems） | 规划（核心自建价值） |
| L2 | Aix.Data / .MySql / .Sqlite | DB 访问抽象 + 轻映射 | 规划 |
| L2 | Aix.Caching / .Redis | 缓存抽象 + Redis 实现 | 规划 |
| L2 | Aix.Gateway / .Kcp | 客户端网关：会话/认证/路由 + 传输（内置 ws 默认实现） | 规划 |
| L3 | Aix.Hosting | 通用宿主 + 启动流程（装载→编排→起服务）+ 管理口 | **已落地**（消息分发/Init 握手、daemon 收尾进行中） |
| L3 | Aix.Cli | 脚手架（dotnet tool / dotnet new 模板）；包管理由 NuGet 体系原生替代 | 规划 |

拆包判据（何时必须拆实现包）与 XIS 模块逐项对位见 [structure.md](structure.md)。
XIS 对位速记：`ENGINE/core→Aix.Core`、`booter+server→Aix.Hosting`、`node+REGISTRY→Aix.Cluster`、
`eps/rpc→消失`（grain 接口 + CodeGen 即 RPC 代理）、`ems→Aix.Entities`、`gateway→Aix.Gateway`、
`kcp→Aix.Gateway.Kcp`、`database/orm→Aix.Data`、`REDIS→Aix.Caching`、
`xtd/lcs/aop/mindb→裁剪`（BCL / 无 VM 隔离问题 / actor middleware 覆盖）。

## 4. 运行时架构：服务模型与编排

**架构原则：不变沉框架，可变沉业务。** 启动/装载/排序/起服务等不变流程沉淀于 `Aix.Hosting`；
这个节点跑哪些服务、按模式怎么微调等可变项，下放业务工程里的 `[Orchestrator]` 方法。

### 两层概念：Service 与 Entity

skynet 中一切皆 service；aix 在 Proto.Actor 上显式分两层：

| | Service（服务层） | Entity（实体层） |
|---|---|---|
| 数量 | 每进程单例，或 manager 拉起的多例 | 海量实例（player、room…） |
| 生命周期 | 四阶段 init/start/stop/shutdown，参与编排 | 出生/消亡（actor 原生） |
| 寻址 | 服务名字符串，进程内注册 / 跨节点发现 | 实体 ID（cluster identity） |

服务即 actor（与 XIS 同构）：名字注册、消息串行；IO 密集服务入口串行、内部自开并发。
服务层已定型：**`ServiceBase` 子类 + `[Service]` 特性**（kind / 依赖 / 实例数）；实体层路由风格待拍板（见 §8）。

### 启动流程

```
扫描程序目录和当前工作目录，建立进程程序集集合和静态命令树
→ server start 按 --name 读取 conf/<name>.toml（可由 --conf 覆盖）
→ 按 [node].type 从进程程序集集合的元数据中选择唯一的 [Orchestrator] 方法
→ 在临时独立环境中调用一次，填写 Orchestration 的服务和配置清单
→ 释放编排环境，加载附加配置，按 Kind 查找启动服务并递归补全服务依赖
→ 校验所选服务和依赖，按累计权重排序（被依赖方累加依赖方的权重，累计大的先起）
→ 启动内置管理服务，按序创建并初始化业务服务，等待停止信号
```

编排语义要点：服务条目用 `Kind` 标识服务，可以覆盖权重与依赖；条目上的 `Depends` **替换**服务声明的依赖；
清单没列的依赖自动补全、与显式重合去重；`Kind` 找不到 / 依赖非单例 / 重复列举 / 成环，
启动期报错。配置桶只记文件路径（装载顺序 = 书写顺序，后装的盖先装的）。组件不是框架概念：
一个组件 = 一个锚服务 + 点前缀 kind + 静态门面（作者模式），报名走服务桶。Init 按依赖顺序逐个调用，
与消息分发一起是下一前沿。

### 编排器与部署模型

编排入口是业务工程中带 `[Orchestrator]` 的同步静态方法。`--name=game1` 选择配置文件，
`[node].type = "game"` 选择下方的 `Game` 方法。多个节点实例可以共用同一份编排。

```csharp
public static class Orchestrator
{
    [Orchestrator("game")]
    public static void Game(Orchestration o)
    {
        o.Config(c => c.Include("conf/db.toml"));
        o.Services(s =>
        {
            s.Add("game.Agent", "game.Alliance");
            if (Node.Mode() == Modes.Dev) s.Add("game.Gm");
        });
    }
}
```

节点类型不区分大小写。同一程序集可声明多种节点的入口，但同一类型在进程程序集集合中只能有一个入口。
编排结束后释放装载环境，只保留配置路径和服务清单等数据，不长期保存业务反射对象或委托。
内置服务和选中程序集中的其他服务可按需动态创建，不会因为被发现就随节点启动。

`libs/` 放框架和依赖，`apps/` 放业务程序集。命令树在进程启动时只建一次。
节点只开放编排入口和所选服务所在程序集中的业务管理命令，同一程序集内不按方法隔离。
其他程序集、纯依赖库和独立命令库不会因为参与扫描或依赖解析就自动开放。

## 5. 配置体系

节点配置 `conf/<name>.toml`（纯数据）与编排器（业务工程中的 C# 代码）按**信任边界分离**：
部署工具生成的配置文件不能执行代码。运行时 `Config` 配置树一棵（文件装载与程序写入共用），
服务 init 阶段读取：

```
conf/<name>.toml（TOML 纯数据；支持 ${VAR} 插值）
   │ Load 装载
   ▼
Booter 按编排方法给出的路径顺序加载附加配置
   │
   ▼
Bind<T>() 类型绑定（未写出的键由类型默认值兜底）
   任意层：未知段/键、类型不匹配 → 启动期拒启（fail-fast）
```

选型：解析库 Tomlyn 2.x（v1 起 `TOML.Parse` 已移除）；不采用 MS.Extensions.Configuration，
级联语义自持；测试栈 xunit。

**Aix.Conf（L0 首包，已落地）**：`Config` 纯静态门面 + `Space` 配置容器；`Load(space, file)` 装载
进有名字的空间，`Get<T>(path)` 路径读（指到段就整段绑成对象，未写出的键由类型默认兜底）、
`TryGet` 兜可能不存在的段、`Set(path, value)` 路径写（运行中改配置）；
COW 并发安全——读无锁直读，写克隆路径原子换根；为低频更新设计。解析库自带基准
（零依赖计时 + GC 分配统计，BenchmarkDotNet 交叉校验），数据记录于包内 `benchmarks/results.md`。

## 6. 工程基线

| 项 | 约定 |
|---|---|
| TFM / 语言 | 全仓库单目标 net10.0（netstandard 多目标搁置，客户端形态明确时重议）；LangVersion latest；nullable |
| SDK | `global.json` 锁 10.0.4xx，`latestFeature` 前滚 |
| Solution | `Aix.slnx`（.NET 10 XML 格式），按包名建解决方案文件夹（`/Aix.Conf/`） |
| 包管理 | CPM：版本只登记在根 `Directory.Packages.props` |
| 版本 | MinVer 从 git tag 推导：`1.0.100-aix.1`；未打 tag 为 `0.0.0-aix.0` |
| 包源 | `nuget.config` 从公网 nuget.org 还原第三方依赖；每项目提交锁文件（`<工程名>.packages.lock.json`，和工程文件放在一起），日常使用 locked mode，还原依赖不涉及发包 |
| 源码结构 | **每包自含**：顶层 `Aix.<Package>/` 下直接放工程文件，源码分在 `{src, tests}`（+ 可选 `benchmarks/`，零依赖仅开发用）；不设仓库级 src/tests 平铺；跨包集成测试放顶层独立目录 |
| 硬性边界 | ① 对外 API 不泄漏 `Proto.*` ② `Proto.*` 走 NuGet 官方包 ③ 仓库级基线不在项目文件重复 ④ 未经要求不 commit/push、不擅引新依赖 ⑤ 每包自含布局 |
| 代码规范 | 单一职责；性能与优雅第一考量（热路径避免分配/LINQ、异步禁同步阻塞）；注释 XML 必填、文风口语化、自洽不引旧框架对照；框架层输出全英文；**禁止临时兼容方案**，两难须抛出沟通 |

## 7. 路线图与现状

| # | 里程碑 | 状态 |
|---|---|---|
| 1 | 仓库基线（net10.0 / CPM / MinVer / slnx / 包源映射） | ✅ 完成 |
| 2 | Aix.Conf 首个项目落地，验证还原、构建和测试 | ✅ 完成 |
| 3 | **Aix.Core 定型**：防腐 API + 服务模型（`[Service]`、生命周期、编排抽象）——最难改的决定 | 进行中（登记/New/名册、Messaging 已落地） |
| 4 | Aix.Hosting：启动流程（装载→编排→起服务）、通用宿主、管理口 | ⬅ 进行中 |
| 5 | Cluster：membership、节点信息、grain RPC，跑通最小多节点 | |
| 6 | Protocol + Gateway：打通客户端接入闭环 | |
| 7 | Entities + Data：打通存盘闭环 | |
| 8 | Ranking / Datasheet / Guid：随上层需求落地 | |
| 9 | Aix.Cli：收尾 | |

## 8. 待拍板与遗留事项

待拍板（阻塞对应里程碑，详论见 structure.md「待拍板」）：

1. **包粒度折中**：首发约 15~18 个包；抽象包是否允许携带零依赖默认实现（如 Gateway 内置 ws）。
2. **实体层消息路由 API 风格**（服务层已定型 `ServiceBase` + `[Service]` 特性）：A. XIS 风格基类 + attribute 路由；
   B. 纯函数式轻封装；C. 函数式骨架 + source generator 路由（**倾向**，首版手写分发）。
3. **序列化基线**：Google.Protobuf（**倾向**，唯一基线）vs MemoryPack。
4. **DB 访问**：Dapper/MySqlConnector 手写轻映射（**倾向**，性能第一）vs EF Core。
5. **ems 路线**：参考 Proto.Persistence 接口、实现自建（**倾向**，游戏语义与事件溯源差异大）
   vs 基于其 provider 扩展。

遗留事项：

- GitHub 远程仓库名与仓内元数据（`RepositoryUrl = github.com/ninecell/aix`）的一致性待确认；
- aix 中文名未定；
- 客户端形态未定，期间 L0 写作保持"少用 net10-only API"软约束，将来补多目标时降低审计成本。
