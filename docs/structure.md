# loshu 项目结构规划

> 状态：**讨论稿**（2026-09-29）。`src/` 尚未落地，首批 csproj 落地前需先解决文末「待拍板」各项。
> 参考材料：[xis.md](../xis.md)（现有 XIS 框架结构与配置格式）、fork 的 protoactor 项目清单。

## 设计原则（承自 XIS，按 C#/NuGet 生态精确化）

XIS 组件化的四条原则继续适用：

1. **单一职责**：功能可独立则独立成库（config、guid、ranker……），一个包只有一个变化的理由。
2. **不与运行时绑死**：通用工具库不依赖 Proto.Actor（对应 xis 中不依赖 skynet），
   也不与服务端/客户端形态绑死，可在非服务端环境（含客户端）使用。
3. **接口实现分离**：有多种实现的库，抽象与实现分包，业务系统按需选取实现。
   与被包装对象（fork）的惯例同构：`Proto.Persistence` + `Proto.Persistence.Sqlite`、
   `Proto.Cluster` + `Proto.Cluster.Kubernetes`。
4. **按依赖引入**：C# 中由 NuGet 体系原生替代 xis 的 manifest/CLI——
   manifest = csproj + CPM（`Directory.Packages.props`）、update = restore、
   release = `dotnet pack`、upload = `dotnet nuget push`（ninecell 源，见 README）。
   不重造包管理；`Loshu.Cli` 仅保留脚手架（对位 `xis init/new`）。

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

- **L0 纯净库**：不依赖 `Proto.*` 与 `Loshu.*`（L0 之间可有依赖）。
  TFM 与全仓库一致为 `net10.0`（多目标已搁置，见「决定记录」）；
  写作保持「少用 net10-only API」软约束，降低将来补多目标的审计成本。
- **L1 防腐核心**：`Loshu.Core`，包装 Proto.Actor 为 service/message 抽象。
- **L2 组件**：依赖 Core / L0；接口实现分离的主要发生地。
- **L3 组装**：进程骨架（Host）与工具链（Cli）。

## 包结构规划

```
src/
│ ── L0 纯净库（不依赖 Proto.* 与 Loshu.*；TFM 同全仓库 net10.0）──
│   ├─ Loshu.Guid                 # 分布式唯一 ID（对位 guid）
│   ├─ Loshu.Config               # 配置管理约定（MS.Extensions.Configuration 之上）
│   ├─ Loshu.Datasheet            # 数值表抽象：加载/校验/热更（对位 datasheet）
│   ├─ Loshu.Ranker               # 跳表排行结构（对位 ranking/ranker）
│   ├─ Loshu.Protocol             # 序列化/消息抽象（对位 protocol/core）
│   ├─ Loshu.Protocol.Protobuf    # protobuf 实现
│   └─ Loshu.Protocol.MemoryPack  # 可选实现，后置
│
│ ── L1 防腐核心 ──
│   └─ Loshu.Core                 # service/message 抽象，包装 Proto.Actor；中间件挂钩
│
│ ── L2 组件（依赖 Core 与 L0；抽象/实现分离处）──
│   ├─ Loshu.Cluster              # 集群抽象：membership、节点信息、grain RPC（包装 Proto.Cluster）
│   ├─ Loshu.Cluster.Seed         # 开发用 seed provider 适配（薄）
│   ├─ Loshu.Cluster.Kubernetes   # 生产 provider 适配（薄，后置）
│   ├─ Loshu.Timer                # 定时/调度组件（对位 timer）
│   ├─ Loshu.Telemetry            # OTel 默认配置 + 消息耗时统计（对位 profiler）
│   ├─ Loshu.Ranks                # 排行榜服务（Core + Ranker；对位 ranking/ranks）
│   ├─ Loshu.Entities             # ems 抽象：实体缓存/自动存盘/BINLOG/恢复
│   ├─ Loshu.Entities.Sqlite      # 存储实现（开发）
│   ├─ Loshu.Entities.MySql       # 存储实现（生产）
│   ├─ Loshu.Data                 # DB 访问抽象 + 轻映射（对位 database + orm）
│   ├─ Loshu.Data.MySql / .Sqlite # 驱动实现
│   ├─ Loshu.Caching              # 缓存抽象（对位 redicache）
│   ├─ Loshu.Caching.Redis        # StackExchange.Redis 实现
│   ├─ Loshu.Gateway              # 客户端网关：会话/认证/路由 + 传输抽象（内置 ws 默认实现）
│   └─ Loshu.Gateway.Kcp          # kcp 传输实现（后置）
│
│ ── L3 组装 ──
│   ├─ Loshu.Host                 # Generic Host 进程骨架、启动编排、优雅停机、http 端口
│   └─ Loshu.Cli                  # 脚手架（dotnet tool / dotnet new 模板；对位 xis init/new）
```

## XIS → loshu 模块对位

| XIS 模块 | 去向 | loshu 对位 |
|---|---|---|
| `xis/` CLI | 缩减 | `Loshu.Cli` 只做脚手架；包管理/发布由 NuGet 体系原生替代 |
| `ENGINE/core` | 自建 | `Loshu.Core`（防腐边界所在地） |
| `ENGINE/booter` + `server` | 自建 | `Loshu.Host` |
| `ENGINE/node` | 合并 | `Loshu.Cluster`（member / member kinds 表达服务分组） |
| `ENGINE/eps` | 消失 | Proto.Cluster grain 接口 + CodeGen 即 endpoint-stub，C# 接口天然是 RPC 代理 |
| `NETWORK/core/client/server` | 包装 | `Loshu.Cluster`（Proto.Remote 覆盖节点间通信） |
| `NETWORK/REGISTRY` | 包装 | `Loshu.Cluster` + provider 适配包（membership gossip） |
| `NETWORK/gateway` | 自建 | `Loshu.Gateway` |
| `NETWORK/rpc` | 消失 | 两级调用统一：actor 消息（Core）+ grain RPC（Cluster） |
| `NETWORK/http` | 合并 | `Loshu.Host`（Kestrel 是宿主端口，不是独立网络组件） |
| `NETWORK/kcp` | 拆 | `Loshu.Gateway.Kcp`（传输实现包，后置） |
| `DATABASE/database` | 拆 | `Loshu.Data`（抽象）+ `Loshu.Data.*`（驱动） |
| `DATABASE/orm` | 合并 | `Loshu.Data`（轻映射，选型待定） |
| `DATABASE/ems` | 自建 | `Loshu.Entities`（抽象）+ `Loshu.Entities.*`（存储）——核心自建价值 |
| `DATABASE/mindb` | 裁剪 | C# 无对应问题 |
| `DATABASE/REDIS` | 拆 | `Loshu.Caching` + `Loshu.Caching.Redis`；`rediserver` 后置再议 |
| `DATABASE/migrating` | 后置 | 随数据层需求立项，避免空壳包 |
| `protocol/core` | 拆 | `Loshu.Protocol`（抽象，L0，客户端可共用） |
| `protocol/sproto`、`protobuff` | 拆 | `Loshu.Protocol.Protobuf` / `.MemoryPack` |
| `ranking/ranker` | 独立 | `Loshu.Ranker`（L0 纯净结构库） |
| `ranking/ranks` | 自建 | `Loshu.Ranks`（L2 服务） |
| `xtd` | 裁剪 | BCL 覆盖；有真实共享代码沉淀再立包 |
| `lcs` | 裁剪 | 无 Lua VM 隔离问题 |
| `aop` | 裁剪 | Proto.Actor middleware 体系（receive/sender/starter）即 actor 级 AOP |
| `config` | 独立 | `Loshu.Config`（L0） |
| `datasheet` | 独立 | `Loshu.Datasheet`（L0） |
| `guid` | 独立 | `Loshu.Guid`（L0） |
| `timer` | 独立 | `Loshu.Timer`（L2，依赖 Core；遵循 XIS 先例不并入 Core） |
| `profiler` | 自建薄包 | `Loshu.Telemetry`（L2，fork 的 Proto.OpenTelemetry 埋点齐全） |

## 里程碑顺序

1. **基线**：全仓库统一单 TFM net10.0（多目标已搁置，现有基线无需调整）
2. **Loshu.Core 定型**：防腐 API 是最难改的决定
3. **Cluster + Host**：跑通最小多节点
4. **Protocol + Gateway**：打通客户端接入闭环
5. **Entities + Data**：打通存盘闭环
6. **Ranking / Datasheet / Guid**：随上层需求落地
7. **Loshu.Cli**：收尾

## 决定记录

- **2026-09-29 · netstandard2.1 多目标搁置**：客户端形态未定，先不管。
  全仓库单 TFM net10.0，现有 `Directory.Build.props` 基线无需调整。
  客户端形态明确（如出现 Unity 需求）时再重议——届时应从第一天就多目标，避免事后审计存量
  net10-only API；期间 L0 写作保持「少用 net10-only API」软约束。

## 待拍板

### 结构性

1. **包粒度折中确认**：首发约 15~18 个包；确认「抽象包携带零依赖默认实现」的折中。

### 选型（阻塞对应里程碑）

2. **Core 的 API 风格**，三个方向：
   - A. XIS 风格 service 基类 + attribute 路由：XIS 用户零迁移成本、路由声明即文档；
     代价是继承树 + 反射路由，且要在 Proto.Actor 生命周期之上再造一套基类模型（"第二套演员模型"风险）；
   - B. 纯函数式轻封装：防腐最薄（改名词、藏类型、补约定）、性能路径直通；大服务消息分发需手写；
   - C. **折中（倾向）**：函数式骨架（无基类）+ source generator 路由——partial 类 + attribute
     生成 dispatcher，不靠继承与反射，保留 XIS 的声明式路由体验；首版手写分发，
     生成器作为 Core 的后续迭代。
3. **序列化基线**：Google.Protobuf（跨语言、工具链成熟）vs MemoryPack（性能最好、锁 C#）。
   倾向：protobuf 为唯一基线，避免 Gateway 多协议复杂化。
4. **DB 访问**：EF Core vs Dapper/MySqlConnector 手写轻映射。
   倾向：手写轻映射（性能第一考量），EF 留给工具场景。
5. **ems 路线**：参考 Proto.Persistence 的接口、实现自建（倾向；binlog/自动存盘/恢复的游戏语义
   与事件溯源差异大），还是基于其 provider 扩展。
