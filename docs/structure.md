# aix 项目结构规划

> 状态：**讨论稿**（2026-09-29 起持续更新）。这份文档记录的是到目前为止的讨论结果和倾向，不是定稿，
> 也不是必须严格遵守的规则：文中的「决定记录」「设计规则」「倾向」都可以重新讨论、推翻，发现更好的做法随时改。
> 它的作用是让后续讨论不必从头再来，而不是限制讨论。
> `src/` 尚未落地，首批 csproj 落地前需先解决文末「待拍板」各项。
> 参考材料：[xis.md](xis.md)（现有 XIS 框架结构与配置格式）、fork 的 protoactor 项目清单。

## 设计原则（承自 XIS，按 C#/NuGet 生态精确化）

XIS 组件化的四条原则继续适用：

1. **单一职责**：功能可独立则独立成库（config、guid、ranker……），一个包只有一个变化的理由。
2. **不与运行时绑死**：通用工具库不依赖 Proto.Actor（对应 xis 中不依赖 skynet），
   也不与服务端/客户端形态绑死，可在非服务端环境（含客户端）使用。
3. **接口实现分离**：有多种实现的库，抽象与实现分包，业务系统按需选取实现。
   与被包装对象（fork）的惯例同构：`Proto.Persistence` + `Proto.Persistence.Sqlite`、
   `Proto.Cluster` + `Proto.Cluster.Kubernetes`。
4. **按依赖引入**：C# 中由 NuGet 体系管理第三方依赖：
   manifest = csproj + CPM（`Directory.Packages.props`），update = restore。
   Aix 暂不发布 NuGet 包；`Aix.Cli` 仅保留脚手架（对位 `xis init/new`）。

### 拆包判据（何时必须拆出实现包）

Lua 时代接口实现分离只能靠手动拆 project；C# 的程序集/NuGet 包本身就是隔离边界，判据如下：

| # | 条件 | 结论 |
|---|---|---|
| 1 | 实现引入第三方依赖（Google.Protobuf、MySqlConnector、StackExchange.Redis……） | 必须拆，否则抽象包被传递依赖污染，按需消费方被迫全量引入 |
| 2 | 实现有 TFM 约束差异（netstandard 兼容 vs 仅 net10.0） | 拆 |
| 3 | 实现发布节奏独立（如 kcp 传输后置） | 拆 |
| 4 | 纯策略差异、零新依赖 | 同包内 namespace 区分即可，防止包爆炸 |

折中（待确认）：**L2 抽象包允许携带零依赖的默认实现**——如 Gateway 内置 ws 传输、仅 kcp 拆包。

## 分层模型

依赖方向严格单向 **L0 ← L1 ← L2 ← L3**（箭头表示"被依赖"）；防腐边界只存在于抽象包内部：
任何对外 API 不得出现 `Proto.*` 类型（AGENTS 硬性边界 #1）。

- **L0 纯净库**：不依赖 `Proto.*` 与 `Aix.*`（L0 之间可有依赖）。
  TFM 与全仓库一致为 `net10.0`（多目标已搁置，见「决定记录」）；
  写作保持「少用 net10-only API」软约束，降低将来补多目标的审计成本。
- **L1 防腐核心**：`Aix.Core`，包装 Proto.Actor 为 service/message 抽象。
- **L2 组件**：依赖 Core / L0；接口实现分离的主要发生地。
- **L3 组装**：进程骨架（Host）与工具链（Cli）。

## 包结构规划

```
（每包一个顶层目录，自含 src/ 与 tests/；规范见 AGENTS.md「硬性边界 · 源码结构」）

── L0 纯净库（不依赖 Proto.* 与 Aix.*，L0 之间可有依赖；TFM 同全仓库 net10.0）──
├─ Aix.Guid/                 # 分布式唯一 ID（对位 guid）
├─ Aix.Conf/               # 配置库：Config 配置树（TOML 装载、${VAR} 插值、路径级读写、类型绑定）（已落地）
├─ Aix.Logging/              # 日志：ILogger 短名方法（Debug/Info/Warn/Error）、级别闸门与内置控制台输出；Serilog 输出在 Aix.Serilog（已落地）
├─ Aix.Serilog/              # 日志的 Serilog 输出实现：控制台/滚动文件的异步输出；只依赖 Aix.Logging 与 Serilog 包，实例由 Aix.Hosting 启动时建好传给 `Logger.Config`（已落地）
├─ Aix.Datasheet/            # 数值表抽象：加载/校验/热更（对位 datasheet）
├─ Aix.Ranker/               # 跳表排行结构（对位 ranking/ranker）
├─ Aix.Protocol/             # 序列化/消息抽象（对位 protocol/core）
├─ Aix.Protocol.Protobuf/    # protobuf 实现
└─ Aix.Protocol.MemoryPack/  # 可选实现，后置

── L1 防腐核心 ──
└─ Aix.Core/                 # service/message 抽象，包装 Proto.Actor；中间件挂钩（骨架已落地：工程、Proto.* 依赖、锁文件，尚无代码）

── L2 组件（依赖 Core 与 L0；抽象/实现分离处）──
├─ Aix.Cluster/              # 集群抽象：membership、节点信息、grain RPC（包装 Proto.Cluster）
├─ Aix.Cluster.Seed/         # 开发用 seed provider 适配（薄）
├─ Aix.Cluster.Kubernetes/   # 生产 provider 适配（薄，后置）
├─ Aix.Timer/                # 定时/调度组件（对位 timer）
├─ Aix.Telemetry/            # OTel 默认配置 + 消息耗时统计（对位 profiler）
├─ Aix.Ranks/                # 排行榜服务（Core + Ranker；对位 ranking/ranks）
├─ Aix.Entities/             # ems 抽象：实体缓存/自动存盘/BINLOG/恢复
├─ Aix.Entities.Sqlite/      # 存储实现（开发）
├─ Aix.Entities.MySql/       # 存储实现（生产）
├─ Aix.Data/                 # DB 访问抽象 + 轻映射（对位 database + orm）
├─ Aix.Data.MySql / .Sqlite/ # 驱动实现
├─ Aix.Caching/              # 缓存抽象（对位 redicache）
├─ Aix.Caching.Redis/        # StackExchange.Redis 实现
├─ Aix.Gateway/              # 客户端网关：会话/认证/路由 + 传输抽象（内置 ws 默认实现）
└─ Aix.Gateway.Kcp/          # kcp 传输实现（后置）

── L3 组装 ──
├─ Aix.Hosting/              # 通用宿主 Server + 启动流程 Booter（装载→编排→起服务）+ 管理口 AdminConsole（已落地）
└─ Aix.Cli/                  # 脚手架（dotnet tool / dotnet new 模板；对位 xis init/new）（骨架已落地）
```

## XIS → aix 模块对位

| XIS 模块 | 去向 | aix 对位 |
|---|---|---|
| `xis/` CLI | 缩减 | `Aix.Cli` 只做脚手架；第三方包管理使用 NuGet |
| `ENGINE/core` | 自建 | `Aix.Core`（防腐边界所在地） |
| `ENGINE/booter` + `server` | 自建 | `Aix.Hosting`（启动流程 + 通用宿主 + 编排，见「服务模型与编排」章） |
| `ENGINE/node` | 合并 | `Aix.Cluster`（member / member kinds 表达服务分组） |
| `ENGINE/eps` | 消失 | Proto.Cluster grain 接口 + CodeGen 即 endpoint-stub，C# 接口天然是 RPC 代理 |
| `NETWORK/core/client/server` | 包装 | `Aix.Cluster`（Proto.Remote 覆盖节点间通信） |
| `NETWORK/REGISTRY` | 包装 | `Aix.Cluster` + provider 适配包（membership gossip） |
| `NETWORK/gateway` | 自建 | `Aix.Gateway` |
| `NETWORK/rpc` | 消失 | 两级调用统一：actor 消息（Core）+ grain RPC（Cluster） |
| `NETWORK/http` | 合并 | `Aix.Hosting`（Kestrel 是宿主端口，不是独立网络组件） |
| `NETWORK/kcp` | 拆 | `Aix.Gateway.Kcp`（传输实现包，后置） |
| `DATABASE/database` | 拆 | `Aix.Data`（抽象）+ `Aix.Data.*`（驱动） |
| `DATABASE/orm` | 合并 | `Aix.Data`（轻映射，选型待定） |
| `DATABASE/ems` | 自建 | `Aix.Entities`（抽象）+ `Aix.Entities.*`（存储）——核心自建价值 |
| `DATABASE/mindb` | 裁剪 | C# 无对应问题 |
| `DATABASE/REDIS` | 拆 | `Aix.Caching` + `Aix.Caching.Redis`；`rediserver` 后置再议 |
| `DATABASE/migrating` | 后置 | 随数据层需求立项，避免空壳包 |
| `protocol/core` | 拆 | `Aix.Protocol`（抽象，L0，客户端可共用） |
| `protocol/sproto`、`protobuff` | 拆 | `Aix.Protocol.Protobuf` / `.MemoryPack` |
| `ranking/ranker` | 独立 | `Aix.Ranker`（L0 纯净结构库） |
| `ranking/ranks` | 自建 | `Aix.Ranks`（L2 服务） |
| `xtd` | 裁剪 | BCL 覆盖；有真实共享代码沉淀再立包 |
| `lcs` | 裁剪 | 无 Lua VM 隔离问题 |
| `aop` | 裁剪 | Proto.Actor middleware 体系（receive/sender/starter）即 actor 级 AOP |
| `config` | 独立 | `Aix.Conf`（L0） |
| `datasheet` | 独立 | `Aix.Datasheet`（L0） |
| `guid` | 独立 | `Aix.Guid`（L0） |
| `timer` | 独立 | `Aix.Timer`（L2，依赖 Core；遵循 XIS 先例不并入 Core） |
| `profiler` | 自建薄包 | `Aix.Telemetry`（L2，fork 的 Proto.OpenTelemetry 埋点齐全） |

## 服务模型与编排（orchestration）

> 依据 xis.md「XIS 服务定义与编排」推导；2026-09-30 收敛，2026-11-04 编排载体定案（见「决定记录」）。

### 两层概念：Service 与 Entity

skynet 中一切皆 service（地址统一）；aix 在 Proto.Actor 上显式分两层：

| | Service（服务层） | Entity（实体层） |
|---|---|---|
| 数量 | 每进程单例，或由 manager 拉起的多例 | 海量实例（player、room…） |
| 生命周期 | 四阶段 init/start/stop/shutdown，参与编排 | 出生/消亡（actor 原生） |
| 寻址 | 服务名字符串，进程内注册 / 跨节点发现 | 实体 ID（cluster identity） |

服务即 actor（与 XIS 同构）：名字注册、消息串行；IO 密集服务入口串行、内部自开并发。
实体层的消息路由风格独立决策（见待拍板），与服务层正交。

### 服务定义

服务是 `ServiceBase` 子类，类上挂 `[Service]` 特性声明身份与依赖：

```csharp
[Service(Kind = "demo.Agent", Depends = ["demo.Counter"])]
public sealed class Agent : ServiceBase;

[Service(Kind = "demo.Gate", Amount = 4)]        // 多实例
public sealed class Gate : ServiceBase;
```

- `Kind`：服务名字符串，全局唯一标识——登记、编排清单、依赖引用同一套名字；
- `Depends`：依赖的服务 kind，只能依赖单例服务；
- `Amount`：实例数量，默认单例（`Amounts.Unlimited` 不限、大于 1 多实例）。

生命周期：`Services.New` 起服务（spawn actor + 登记名册）；Init 按依赖顺序逐个调用，
与消息分发一起是下一前沿。

### 编排：业务工程里的 IOrchestrator

**架构原则：不变沉框架、可变沉业务。** 节点启动、程序集装载、依赖展开、累计权重排序、逐个起服务
等不变流程沉淀于 `Aix.Hosting`；这个节点跑哪些服务、按模式怎么微调等可变项下放业务。

编排器是业务工程里的一个普通 .cs 类，随工程一起编译、随业务程序集一起被装载：

```csharp
// Orchestrator.cs —— 每个业务工程一个
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate() =>
        new Orchestration()
            .Conf(c => c.Include("conf/db.toml"))          // 配置桶：额外装载的配置文件
            .Services(s =>
            {
                s.Add("demo.Agent", "demo.Counter");      // 服务桶：本节点的业务
                if (Node.Mode() == Modes.Dev)             // 条件表达就是普通 C#
                    s.Add("demo.Gm");
            });
}
```

两个装桶方法都返回自身：链着写是一句，拆成两句各装各的也行；桶类型不露面，使用者只见
闭包参数 `c`/`s`。

规则：

- **有且只有一个**：框架在装载完的程序集里扫 `IOrchestrator` 实现，0 个或多个都启动报错
  （共享库里放编排器会跟节点工程的撞上，当场拦住）；要求 public 无参构造；
- **调用一次即弃**：`Orchestrate()` 返回后实例与类型即弃，框架长期持有的只有清单里的
  kind 字符串等纯数据——不钉住业务程序集，热更的路不被框架自己堵死；
- **没有组件桶**：组件不进框架词表，它是作者模式——锚服务 + 点前缀 kind + 静态门面，
  捆绑写在锚服务自己的 `[Service(Depends)]` 里；报名走服务桶，配置走配置桶；
- **配置桶只记账**：记要额外装载的配置文件路径，装载顺序 = 书写顺序、后装的盖先装的，
  装载是 Booter 的事；
- **依赖补全**：清单没列的依赖自动拉起；显式列出与补全拉进重合时去重（显式条目带它的参数）；
- **条目级 `Depends` 为替换语义**：条目上写了就替换该服务特性里的 `Depends`；
- 对账错误启动期报清楚：kind 没登记（报出被谁引用）、依赖非单例、同一服务列两次、
  成环（报出环路径）；
- 条件表达就是 C# 本身（`if`/`&&`）：模式用 `Node.Mode()` 取，配置特例用 `Configure.Set` 写。

### 部署模型

通用宿主（框架侧，不随业务变）+ 程序集（`manifest.toml` 的 `[libs]` 列组件与第三方依赖、
`[apps]` 按节点类型列业务程序集）
+ 每节点一份 `node.toml`。开新节点 = 拷贝产物 + 换配置文件；无每节点 csproj，也无独立的
编排文件——编排器就住在业务工程里。ops/装服工具只生成纯数据文件（toml），不给代码执行能力。

## 里程碑顺序

1. **基线**：全仓库统一单 TFM net10.0（多目标已搁置，现有基线无需调整）
2. **Aix.Conf**（首个项目，已落地）：`Config` 门面 + `Space` 配置容器（TOML 装载、`${VAR}` 插值、
   路径级读写、段绑定）；验证还原、构建和测试
3. **Aix.Core 定型**：防腐 API + 服务模型（`[Service]` 定义、服务生命周期、编排抽象）——最难改的决定
4. **Aix.Hosting**：启动流程（装载→编排→起服务）、通用宿主、管理口
5. **Cluster**：membership、节点信息、grain RPC，跑通最小多节点
6. **Protocol + Gateway**：打通客户端接入闭环
7. **Entities + Data**：打通存盘闭环
8. **Ranking / Datasheet / Guid**：随上层需求落地
9. **Aix.Cli**：收尾

## 决定记录

- **2026-12-15 · Serilog 输出从 Aix.Hosting 拆成 Aix.Serilog，输出实例直接传给 `Logger.Config`**：Aix.Hosting 要保持
  可热更，但日志管道里的 `SerilogProvider` 实例是 Aix.Hosting 里的类，被日志门面长期持有（门面在进程里常驻），
  Aix.Hosting.dll 就卸不掉。三个类（`SerilogProvider`/`SerilogPipeline`/`FileWriter`）搬进只依赖 `Aix.Logging` 的
  Aix.Serilog；装载方式不变（启动扫描进名册，每个 dll 一个可卸载 ALC），约定 Aix.Serilog 不热更（补丁包里不带它，
  改了就重启）。选输出实现不再登记：`Logger.Register` 连同「Config 之前登记一次」的整套规矩删除，Aix.Hosting 启动时
  `Logger.Config(logging, new SerilogProvider(logging))`，实例归 Logger 所有（接住了随 `Logger.Dispose` 释放，没接住
  当场释放）。作废：12-14 记录里「Serilog 输出归 Aix.Hosting」「Aix.Hosting 用模块初始化器自登记」「经 `Logger.Register`
  登记一次」三条。
- **2026-12-14 · 日志库与输出实现分离：Aix.Logging 不依赖 Serilog，Serilog 输出归 Aix.Hosting**：各模块依赖的
  是 `ILogger` 接口而不是实现，所以 Aix.Logging 只留门面（短名方法、级别闸门、模板统计）、`ILoggerOptions`
  约定和内置控制台输出，不另抽 `Aix.Logging.Serilog`（那会让要用日志的项目纠结引哪个库）。外部输出实现在
  `Logger.Config` 之前经 `Logger.Register` 登记一次（全进程单槽，重复登记或配置后登记直接报错），Aix.Hosting
  用模块初始化器自登记 `SerilogProvider`；配置里不出现实现名。门面出厂自带默认控制台管道，起服前就能写日志，
  `Logger.Config` 时已拿到的 `ILogger` 自动切到正式管道。作废：10-13 记录里 `LogFactory`「带控制台和文件两路
  输出」的说法——输出实现在 Aix.Hosting，Aix.Logging 只管管道的建立与切换。
- **2026-11-05 · 组件桶删除，编排清单 = 服务 + 配置两份**：组件不进框架词表，它是作者
  模式——锚服务 + 点前缀 kind + 静态门面，报名走服务桶、配置走配置桶；配置桶记账不装载
  （`c.Include(path)` 只记路径，装载顺序 = 书写顺序，后装的盖先装的，装载归 Booter）。
  作废：编排器里的 Components 桶与"组件是一个名字代表一捆"的说法。
- **2026-11-04 · 编排放进业务工程，载体定为 IOrchestrator 普通类**：每个业务工程一个
  `IOrchestrator` 实现（`Orchestrate()` 返回服务/配置两份清单），随工程一起编译、随业务
  程序集一起被装载；框架装载完程序集后扫描——有且只有一个，调一次即弃，长期只留 kind
  字符串等纯数据（不钉住业务程序集，热更不被框架堵死）。启动顺序由框架从 `[Service(Depends)]`
  算：依赖补全 → 累计权重排序（成环启动即报错）→ 按序 `Services.New`。`manifest.toml` 与
  `[node]` 配置保留原职责（程序集清单、节点参数），与编排代码按信任边界分离。
  作废：csx 形态及其构建期校验前提（普通 .cs 天生随工程编译）、Modes 表 / Auto /
  四阶段 static 生命周期旧稿（服务定义已定型为 `ServiceBase` 子类 + `[Service]` 特性）。
- **2026-10-29 · Config 接口重排：空间取代 main，读写各留一条正路**：main 机制整个删掉——
  `Load(space, file, opt)` 把文件装进一个有名字的空间，进程里随处 `Space(name)` 取同一棵树，
  `Config.Main` 不复存在（Aix.Hosting 用常量 `main` 当空间名，只是约定，库不认识任何特权名字）。
  同一空间装不同文件会合并（沿用 Set 的合并规则：只盖后装文件里写出来的键、后装的盖先装的、
  数组整个替换），这一并落地了 9/30 定下的「路径级 overlay」（组织基线 + 节点覆盖）；
  同一个文件往同一空间装两遍直接报错（按完整路径判定，防启动流程装错）。
  不带空间的 `Load(file, opt)` 是临时容器，谁调用谁持有（manifest 这类用完就扔的，名字空串、不进空间表）。
  类型切法：`Config` 收成纯静态门面（装载、空间登记、TOML 解析），`Space` 是实际的配置容器——
  树、读 Get、写 Set、名字（`Name`）与来源文件（`Files`）都在它身上，另有 `Config.Spaces()`
  列出已装载的空间名；辅助类型改短名（`Section`/`Variables`，内部还有 `Binder`/`Expander`）。
  装载参数收进 `LoadOptions`（第一项：`${VAR}` 变量源），Load 的参数面不再增加。
  读只有一条路：`Get<T>(path)`——路径指到段就把整段绑成对象（段不存在报错），指到单个键就转成
  数字/字符串；`TryGet<T>` 留给可能不存在的段，`Sections(path)` 列子段名（manifest 枚举节点类型用）。
  写留 `Set(path, value)`（运行中改配置，如调日志级别）。
  删除：路径裸读 `Get`/`TryGet`、类型整体写 `Set<T>`、`Bind` 与类型段名推导、`[ConfigSection]`
  特性、按「类型里唯一的字符串键字典属性」收未知键的暗规则——未知键的出口只剩继承
  `Section`（收进 `Extra`，等于明说这个段允许带自定义参数）。原先靠暗规则吃的
  键不定子段（datasource.main/minor 这类）改用 `Get<Dictionary<string, T>>(path)` 整表读。
- **2026-10-22 · 热更只保证换手不丢，不保证崩溃不丢**：换版换手能把旧实例的状态交给新实例，前提是
  换手那一刻新旧两个世界同时活着——旧实例还在内存里，值能直接搬过去。崩溃没有这个前提：进程或
  actor 崩溃时旧世界已经死了，没有任何机制能从死对象里把值搬出来，只剩「崩溃前就存到外面」一条路。
  aix 从未承诺过崩溃不丢，这条写出来是把一直如此的事实定成明文：**换版协议只保证正常换手状态不丢，
  不保证崩溃后状态还在**。崩溃重启后的服务就是全新实例、状态全默认（Proto.Actor 的 Restart 本来
  就是重跑创建函数造新实例，与 skynet 的「call 出错传播、服务状态不救」同一语义），不为此新增机制，
  换版协议也不背「定期把状态存成字节」的义务——何时存、存到哪、和换版怎么排序，每一件都会让本来
  就复杂的换版更复杂。个别确实崩溃不得丢的服务（如跨服匹配队列），用业务自己的手段：定期落盘、
  写库，走 Aix.Entities / Aix.Data 那条线——那是持久化问题，不是热更问题，两边不耦合。
- **2026-10-13 · 日志：各组件统一用 Microsoft.Extensions.Logging 的 ILogger 写日志，写日志统一用短名，
  输出由 Serilog 实现，日志组件自己不丢日志**：Proto.Actor 自己就用 Microsoft.Extensions.Logging，所以不另造
  日志接口：各组件和业务代码只引用它的抽象包，拿 `ILogger` 写日志；全仓库统一用 `Aix.Logging`（L0，只依赖
  抽象包）加的短名方法 Debug/Info/Warn/Error（Info=Information、Warn=Warning，
  级别没开时自己短路不进日志——Logging 的 Log 扩展不先查级别）；同一个包按 `[logging]` 配置建出全进程共用的一个
  `LogFactory`，带控制台和文件两路输出。不做专门写日志的 actor（日志要在 ActorSystem 启动前就能用、关闭后还能
  写），集中写入由写入线程承担：每路输出一条先进先出的队列加一个专用写入线程，所以同一进程里多个 ActorSystem、
  任意多个线程同时写同一个文件也不会写乱；文件里的先后就是进队列的先后，同一个 actor 写的日志、有先后因果的
  日志都保持顺序（不同线程"同时"写的两条本来就没有先后）。硬规则：日志不能因为日志组件自己的策略而丢失——
  队列满了让写日志的调用等待；唯一允许丢的是文件写不进去（如磁盘满），这时在标准错误输出上报告，恢复后先往
  文件里补一条说明（丢了多少条、丢在哪段时间）；启动时文件就写不进去，进程直接启动失败。为此改掉了 Serilog
  几处会丢日志的默认值：异步队列满了丢弃（改为等待）、文件写满 1 GB 停写（改为换新文件接着写）、只保留最近
  31 个文件（改为默认不删，按 `retainDays` 天数清理）、文件打不开后隔 30 分钟才重试（改为 1 秒）。多个进程不写
  同一个文件，需要汇总时由外部收集程序汇总。留给 Aix.Hosting 的接入：最先创建 `LogFactory`、最后释放，并在
  创建任何 ActorSystem 之前交给 `Proto.Log.SetLoggerFactory`——Proto.Actor 的日志工厂是全进程共用的一个静态值，
  部分组件创建时就把 logger 存下来，之后再换不会全部生效。
- **2026-10-13 · 节点之间的消息和存盘的状态，变成字节时用 MemoryPack，且一开始就用 VersionTolerant 模式**：
  Proto.Remote 把消息对象变成字节时，用哪个序列化器是可以注册配置的（优先级高的先选）；默认只有
  protobuf 和 JSON 两个，不是 protobuf 类型的消息会掉到 JSON，那是最慢的一种——所以不配置就等于选了最差。
  结论：aix 启动时注册 MemoryPack 为最高优先级的序列化器，业务消息类型和 aix 自己的框架消息类型都标
  `[MemoryPackable]`；并且从第一天起就用 VersionTolerant 模式（每个字段编号，缺字段跳过），因为升级时新旧
  节点并存要互相读得懂、存盘的状态要能被换版后的代码读回，而这个模式事后再切会让已有的字节全部作废。
  只换这一处。Proto.Remote 给消息加的那层说明（发给谁、谁发的、什么类型）和批次的编码、gRPC 接口定义，
  以及 Proto.Actor 自己内部消息的类型（PID、Terminated、集群控制消息等约 70 个）保持 protobuf，不改 fork：
  这两处字节很少、编码耗时占比小（估计不到 10%，未实测），改动却要重写 Proto.Remote 最复杂的组包和连接
  代码，与「少改 fork、在 aix 层封装」的方向相反；而且跨语言的代价只在业务消息这一处付一次（MemoryPack
  格式公开、不复杂，别的语言可以自写解析器读它，失去的是 protobuf 现成的多语言工具链和语言中立的 .proto
  说明书），另两处保留 protobuf 换不回任何跨语言能力——非 C# 节点要加入集群，无论如何都得完整实现
  Proto.Remote 的节点间协议。配套规则：消息类型里不用 `object` 和多态字段；类型名用不带程序集版本号
  的名字，热更、升级后仍能找到同一个类型；网关不得把客户端发来的字节直接交给 MemoryPack 解析（它对格式
  错误的字节没有保护）。后续核对点：Aix.Core 跑通后做一次节点间往返测试，若打包编码耗时超过远程通信总
  耗时的 15%，再考虑换打包层的编码；否则不动。客户端协议（Gateway）用什么格式是另一个问题，仍在待拍板。
- **2026-10-10 · 热更列为第一设计要素，逻辑与状态分离**：热更是运营期常态（线上替换业务逻辑、不重启
  不断服），其约束必须在 Aix.Core 状态模型定型前生效——状态一旦放进静态字段，热更只剩反射逐字段搬迁
  一条路。结论：服务与实体的运行时状态由框架统一持有、按服务名/实体 ID 键控存取，业务代码
  （attribute + static）是纯逻辑，热更只替换代码、状态原地保留；业务拆逻辑程序集（服务声明、handler，
  热更时替换）与数据程序集（状态与消息类型，热更时不替换），状态对象类型不受替换影响，规避
  AssemblyLoadContext 换版本时的类型身份问题；状态只存可序列化数据与按 ID 表达的引用，不存 PID、
  委托、Type、网络连接等依赖特定代码版本的引用——同一约束兼服务热更、Aix.Entities 存盘/恢复、
  handler 纯函数化单测；静态字段仅放可重建的派生缓存（判据：程序集替换后变空重来是否安全）；
  更新分两级——热更只改逻辑，状态结构变更走停服升级（bootstrap 的 Upgrade 模式）配合 Aix.Entities 迁移。
- **2026-09-30 · Config 重定位为通用配置库（文件即源）**：废弃「代码注册实例 + 文件仅覆盖」的
  IConfigStore/overlay 模型——它把 bootstrap 用法当成了库契约，导致文件不能独立成树、
  使用前必须先注册类型。新模型：`Config` 一棵树，`Load` 装载即得（无需预注册），
  `Get/TryGet(path)` 路径读，`Set(path, value)` 路径写（对象分解后按写出的键合并，支持复杂对象，
  不限于全限定名叶子），`Set<T>(obj)` 类型整体写，`Bind<T>()` 类型绑定——未写出的键由类型默认
  兜底，段内未知键/类型不匹配抛错（给类型使用方保留 fail-fast）。
- **2026-09-30 · 仓库布局定为每包自含**：每包顶层 `Aix.<Package>/{src,tests}`（XIS 目录直觉同构，
  Azure SDK for .NET 先例），不设仓库级 src/tests 平铺；规范写入 AGENTS.md 硬性边界第 5 条。
  根级 Directory.Build.props / Directory.Packages.props / nuget.config 按路径级联不受影响，
  且解锁按包 Directory.Build.props 覆盖点；跨包集成测试将来放顶层独立目录。
  有性能基准需求的包可加第三目录 `benchmarks/`（自带计时循环的控制台工程，零外部依赖，
  仅开发不发包；Aix.Conf 首个落地，基准数据复用 tests/ 的 server.toml，结果记录在包内 results.md）。
- **2026-09-30 · 运维层配置定为 TOML，Aix.Conf 首包落地**：节点配置 `node.toml`（对位
  XIS 的节点配置/game.cnf）是纯数据格式，与 bootstrap.csx 按信任边界分离（ops/装服工具生成的
  文件不给代码执行能力）；级联第三层为**路径级 overlay**（`gateway.addr` 只覆盖显式写出的键），
  未知段/路径、类型不匹配启动期拒启（与 csx 构建期校验对称）；`${VAR}` 插值（`:-` 默认、`$$`
  转义、单次展开），变量链 `--var` → 环境变量，密钥不落盘；配置段名约定 `[ConfigSection]`
  特性优先、否则类型名去 Options 后缀小写。解析库 **Tomlyn 2.x**（注意 v1 起改为
  `TomlSerializer` API，旧 `TOML.Parse` 已移除）；测试栈 xunit。**不采用**
  MS.Extensions.Configuration：级联语义自持，仅借鉴其 env/cmdline 覆盖思想（`--set` 插槽后置）。
- **2026-09-30 · bootstrap 形态定为 csx**：编排文件为单个表达式、宿主加载求值（XIS 拓扑同构）；
  构建期校验为必须设施。同日一并收敛：服务即 actor（单例/多例，Auto 标识框架直启 vs manager
  拉起）、四阶段 Call/Send 不对称生命周期（aix 以 WhenAll 增强广播可等待性）、Depends 条目
  覆盖为替换、Components 与 Modes 正交（include 只写配置不启动服务）、组件默认配置长在
  options record 属性上、同名组件重复声明报错、服务层 API 定型为 attribute + static 无基类。
- **2026-09-30 · 框架/业务分离原则**：节点启动、编排对象加载、停止等不变流程沉淀框架
  （Aix.Hosting / Aix.Boot）；具体服务集合与顺序等可变项下放业务（bootstrap）。
  部署模型：通用宿主 + 全量服务程序集 + 每节点一份 bootstrap 文件，无每节点 csproj。
- **2026-09-29 · netstandard2.1 多目标搁置**：客户端形态未定，先不管。
  全仓库单 TFM net10.0，现有 `Directory.Build.props` 基线无需调整。
  客户端形态明确（如出现 Unity 需求）时再重议——届时应从第一天就多目标，避免事后审计存量
  net10-only API；期间 L0 写作保持「少用 net10-only API」软约束。

## 待拍板

### 结构性

1. **包粒度折中确认**：首发约 15~18 个包；确认「抽象包携带零依赖默认实现」的折中。

### 选型（阻塞对应里程碑）

2. **实体层消息路由的 API 风格**（服务层已定型为 attribute + static 无基类，本项仅剩实体层），三个方向：
   - A. XIS 风格 service 基类 + attribute 路由：XIS 用户零迁移成本、路由声明即文档；
     代价是继承树 + 反射路由，且要在 Proto.Actor 生命周期之上再造一套基类模型（"第二套演员模型"风险）；
   - B. 纯函数式轻封装：防腐最薄（改名词、藏类型、补约定）、性能路径直通；大服务消息分发需手写；
   - C. **折中（倾向）**：函数式骨架（无基类）+ source generator 路由——partial 类 + attribute
     生成 dispatcher，不靠继承与反射，保留 XIS 的声明式路由体验；首版手写分发，
     生成器作为 Core 的后续迭代。
3. **序列化基线**：服务端内部（节点之间的消息、存盘的状态）已定 MemoryPack（见决定记录 2026-10-13）。
   剩下的问题是客户端协议（Gateway 与游戏客户端之间）用什么：protobuf（跨语言、工具链成熟）还是也用
   MemoryPack（客户端若是 C#/Unity 则可行）；以及服务端内部与客户端两套格式并存是否可接受。
   早先的倾向「protobuf 为唯一基线，避免 Gateway 多协议复杂化」现在只对客户端协议这部分还成立。
4. **DB 访问**：EF Core vs Dapper/MySqlConnector 手写轻映射。
   倾向：手写轻映射（性能第一考量），EF 留给工具场景。
5. **ems 路线**：参考 Proto.Persistence 的接口、实现自建（倾向；binlog/自动存盘/恢复的游戏语义
   与事件溯源差异大），还是基于其 provider 扩展。
