# ServiceVM 项目结构与调整计划

> 2026-12-18 · 讨论稿，随实施更新。本文记录工程怎么分、现有代码往哪里去、怎样逐步验证。设计目标、实验依据与限制见 [ServiceVM.md](ServiceVM.md)。本文不是已完成的改动，也不是要求一次性建立所有工程的清单。

**保留服务，替换这一代业务执行环境。** 这句话是划分工程的依据：谁一直管理这个服务，谁只执行这一代业务，双方必须共同认识什么？

## 1. 当前共识与待讨论项

| 事项 | 当前状态 | 对后续工作的影响 |
|---|---|---|
| 从现有 `Aix.Core` 抽出 `Aix.Runtime` | **已同意这个拆分方向** | Actor、邮箱、服务登记和运行管理有独立归属。具体先搬哪些文件，逐步讨论 |
| `Aix.Core` / `Aix.Service` | **优先讨论的命名方案** | 用 `Aix.Core` 表示两侧共同依赖的基础，用 `Aix.Service` 表示业务开发及执行框架。下文按这对暂名推演，未决定改名、命名空间和迁移方式 |
| `Aix.Artifacts` | **待定** | 先明确构建端写什么、运行端读什么，再决定与 `Aix.Dev` 合并还是独立 |
| `Aix.Builtin` | **待定** | 后面再决定内置服务留在 `Aix.Hosting`、独立成包或按职责分开。先不要求搬迁 |
| 其余目录、接口、实施次序 | **建议** | 每次只决定当前工作需要的部分。未讨论到的部分不视为已同意 |

**和第一版构想的名称对照：** 原提案 `Aix.Contracts` → 本文暂称 `Aix.Core`；原提案中私有装载的 `Aix.Core` → 本文暂称 `Aix.Service`。不再另外规划一个同职责的 `Aix.Contracts`。`Aix.Shared` 容易被理解为凡是共用的代码或数据都放进来，`Aix.Cache` 更适合表示缓存本身。

下文用“**现有 Core**”指当前仓库的 `Aix.Core`，用“**目标 Core**”指拆分后两侧共同依赖的基础工程。源码链接指向拆分前的文件。

## 2. 先看一个服务实例

按 [B1 基准](ServiceVM.md#loading)，每个服务实例的每一代拥有一个私有 ALC（AssemblyLoadContext，程序集加载上下文）。ServiceVM（Service Virtual Machine，服务级逻辑虚拟机）是这套业务执行环境，不是另外启动一个 .NET 运行时。

```text
节点宿主 Aix.Hosting                    选择版本，编排启动，协调多服务换版
  └─ Aix.Runtime
       └─ game.Agent:17                同一次服务存续内保留
            ├─ Actor、地址、邮箱
            ├─ 宿主上下文、进行中的工作、资源使用权
            ├─ 现役入口 ──► V1 私有 ALC：Aix.Service + Game + 私有依赖
            └─ 候选入口 ──► V2 私有 ALC：Aix.Service + Game + 私有依赖

两代业务与宿主共同使用同一份 Aix.Core；准备中的 V2 不能正式接单。
```

以 `game.Agent:17` 请求 `game.Guild:1` 为例：

1. Agent 所在环境的 `Aix.Service` 把请求对象编码成字节。它知道请求类型、编号和格式版本。
2. `Aix.Runtime` 通过目标 Core 定义的接口接收地址、消息头和字节，查地址、投递、关联请求。它不需要知道 `JoinGuildRequest` 是哪个 C# 类型。
3. Guild 所在环境的 `Aix.Service` 用自己的类型解码、调用业务方法、编码回复。Agent 收到回复后在自己的环境解码。
4. Guild 换版时，Agent 已取得的 `Reference` 仍能找到原服务。只换 Guild 的业务执行环境，不停止原 Actor 再创建一个同名 Actor。真正停止后重建的同名服务则是另一个实例。

**一个工程不等于一个服务，一个文件也不等于一个运行中的程序集。** Agent 和 Guild 可以同在 `Game.dll`，两个 Agent 实例也可以读取同一份文件。独立装载后，它们的业务类型、普通静态字段和处理表各自独立。无需强制每个服务建一个工程，也无需为每个实例复制一份磁盘文件。

## 3. 三个核心工程怎么分

```text
编译引用方向（箭头指向被引用的工程）

Aix.Hosting ──► Aix.Runtime ──► Aix.Core ◄── Aix.Service ◄── 业务工程
                    │               ▲
                    ├──► Aix.Alc    └── 宿主和私有环境使用同一份类型
                    └──► Proto.Actor
```

图中只画目标主干，省略通用库、工具及尚未决定归属的内置服务。**宿主能调用业务，不等于宿主工程必须引用业务实现。**

| 目标工程 | 回答的问题 | 建议放入 | 不放入 |
|---|---|---|---|
| `Aix.Core` | 双方用什么交互？ | 地址值、实例和代次标识、字节消息与错误表示、宿主能力接口、业务执行入口，必要的启动及状态交接数据格式 | Actor 实现、业务基类、具体业务消息、全局业务类型表、编解码库、缓存和资源的实际实现 |
| `Aix.Runtime` | 服务如何持续运行？ | Actor、邮箱、寻址、实例登记、业务环境的创建与退役、消息投递、回复关联、工作及资源管理 | 具体 `ServiceBase` 子类、业务处理表、业务消息类型、长期保存的业务委托 |
| `Aix.Service` | 开发者如何写服务？一代业务如何执行？ | `ServiceBase`、`[Service]`、`Reference`、业务上下文、`Request<T>` / `Response`、处理表、编解码、状态及恢复、编排写法 | 进程级 ActorSystem、全局实例名册、真实连接的最终释放权、节点版本决策 |

### 3.1 目标 Core 只放双方必须共同认识的类型

- 宿主提供的能力由 `Aix.Runtime` 实现，例如查询服务、投递消息、访问受控资源。业务通过目标 Core 中的接口调用。
- 业务执行入口由 `Aix.Service` 实现，例如创建当代实例、派发消息、导出和恢复状态。宿主通过目标 Core 中的接口调用。
- 宿主按正式产物描述在私有环境内装载入口实现，取得符合共享接口的对象。找不到入口、接口身份不一致或所需能力不兼容，拒绝该次创建或换版。
- `IServiceHost`、`IServiceEntry`、`Packet`、`StateSnapshot` 是讨论用的名字，并非已确定的公开接口。目标 Core 尽量只依赖 .NET 基础类库，不暴露 `Proto.*` 类型。

判断一个类型是否应该进目标 Core：**双方是否必须在运行时把它认成同一个类型？** 两个服务都用 `LoginRequest`，不代表它应该进目标 Core。两边可分别装载协议程序集，只对消息编号和数据格式达成一致。

### 3.2 Runtime 管理 ServiceVM，Service 执行业务

建议在 `Aix.Runtime` 内先用 `VM/` 目录表达宿主对执行环境的管理，不预建 `Aix.ServiceVM` 工程。

```text
Aix.Runtime                                 Aix.Service（每实例每代私有）
  ServiceActor                                业务执行入口实现
    ├─ Actor 上下文                             ├─ ServiceBase 实例
    └─ 当前及候选环境                           ├─ 重新注入的业务上下文
         └─ ServiceVM                          ├─ 业务类型、配置类型、处理表
              ├─ 装载上下文                     ├─ 消息编解码器
              └─ 业务执行入口 ─────────────────► └─ 必保状态与私有缓存
```

宿主必须持有现役入口，在准备期间也会持有候选入口。要求是这些引用可以列出、替换、释放，消息队列、工厂、日志、后台任务和换版记录不能另外长期保存业务对象。共享接口背后的实现仍可能属于旧环境。

共享是本次换版的安排，不是永不更新的承诺。目标 Core 的类型身份改变时，需要协调所有依赖它的参与者。宿主自身换版也要明确由谁继续持有资源、接管协调及观察卸载。不能把“宿主职责”“装在默认环境”“本次不换”“技术上不可回收”当成同一件事。

## 4. 现有 Core 的代码去向

不是整目录搬迁。下表按运行职责拆解，先保留能复用的算法，改变不再成立的对象关系。

| 现有代码 | 目标归属与调整 |
|---|---|
| [Services.cs](../Aix.Core/src/Services.cs#L15) | ActorSystem、创建、重启、登记进 Runtime。`New<T>` 等便利写法留 Service，先解析为 `kind`。工厂按生效版本创建环境，不捕获旧 `Type` 或旧实例 |
| [Identity.cs](../Aix.Core/src/Service/Identity.cs#L6) | `Identity` 值及构造放目标 Core；`Counters` 和 `Next` 的编号分配放 Runtime。不能每个私有环境从头分配全局编号 |
| [Reference.cs](../Aix.Core/src/Service/Reference.cs#L9) | 拆成目标 Core 的服务地址、Runtime 的 Actor 寻址登记、Service 的业务 `Reference`。`Get<T>` 在本地解析 `kind` 后向宿主查询；筛选委托在本地执行 |
| [Meta.cs](../Aix.Core/src/Service/Meta.cs#L6)、[Meta.Cache.cs](../Aix.Core/src/Service/Meta.Cache.cs#L7)、[Meta.Resolver.cs](../Aix.Core/src/Service/Meta.Resolver.cs) | 服务描述保留 `Kind/Amount/Depends/Weight`、入口名字和版本信息；`Class/Conf` 及处理表只留在当代 Service。取消进程内按 `kind` 唯一缓存业务 `Type` 的假设 |
| [Runtime.cs](../Aix.Core/src/Runtime/Runtime.cs#L16)、[Runtime.Handler.cs](../Aix.Core/src/Runtime/Runtime.Handler.cs) | 非泛型 Actor 留 Runtime，持有可替换入口；反射创建实例、`Setup`、业务配置验证、建立处理表移到 Service，每代都要执行相应步骤 |
| [Context.cs](../Aix.Core/src/Runtime/Context.cs)、[Header.cs](../Aix.Core/src/Messaging/Header.cs) | 真实 Actor 上下文与 Proto 消息头归 Runtime。Service 向业务提供自己的上下文和访问接口，不让业务直接持有 Proto 对象 |
| [Message.cs](../Aix.Core/src/Messaging/Message.cs)、[Runtime.Dispatcher.cs](../Aix.Core/src/Runtime/Runtime.Dispatcher.cs) | Service 编解码、按消息编号选处理方法、把业务异常转换为错误码和文本；Runtime 投递、关联回复和处理超时。自动回复、手动回复、失败和迟到回复一起改 |
| [Mailbox/](../Aix.Core/src/Mailbox/)、[PriorityMailboxQueue.cs](../Aix.Core/src/Mailbox/PriorityMailboxQueue.cs#L134) | 移到 Runtime。保留优先队列、公平调度及容量策略；发送侧将优先级写入消息头，宿主按允许的类别核验，不靠接收方识别业务接口 |
| [Runtime.Lifecycle.cs](../Aix.Core/src/Runtime/Runtime.Lifecycle.cs)、[Builtin.cs](../Aix.Core/src/Messaging/Builtin.cs) | Runtime 调度，Service 执行业务钩子。区分首次启动、每代恢复、正式接手。替换跨环境的 `object?[]` 参数；管理消息与通用生命周期分开 |
| [ServiceBase.cs](../Aix.Core/src/Service/ServiceBase.cs)、[StateStore.cs](../Aix.Core/src/Service/StateStore.cs)、[Transfer.cs](../Aix.Core/src/Reloading/Transfer.cs) | 业务状态及转换放 Service。旧代导出、新代恢复，宿主协调时点。复用可验证的算法，不跨代直接传 `Live` 对象或依赖全局反射缓存 |
| [Runtime.Reloader.cs](../Aix.Core/src/Runtime/Runtime.Reloader.cs)、[Transaction.cs](../Aix.Core/src/Reloading/Transaction.cs) | 旧原型不作为兼容约束。Runtime 管单实例准备、退出、取消和回收，Hosting 管节点决策。记录只留实例、代次、阶段和错误数据，不长期保存业务 `Type`、异常、任务或回调 |
| [Configure.cs](../Aix.Core/src/Configure.cs) | 宿主持有基础配置快照，Service 绑定和验证自己的配置类型。候选读取目标配置，不提前改现役配置 |

三个需要单独验证的地方：

1. **实例身份、业务代次和正式产物版本分别记录。** 同名服务重建、同一产物重新装载、原实例热更是三种不同情况。已有引用应能跨业务换版使用，旧代资源操作和回调却不能自动获得新代权限。
2. **消息编码不等于状态迁移。** 首轮可用独占字节验证消息；状态交接格式另定，必须验证 `Hero[]`、对象别名、环、键冲突以及取消时旧对象不被修改。配置重新绑定，不应把旧配置当业务进度迁移。
3. **邮箱为空不等于工作完成。** `await Request()` 的旧调用链还需要回复和下游服务。优先消息不能抢占执行中的方法。`Call(callback)` 是否保留待定；若保留，回调属于调用方当代，不能让旧委托随系统消息在提交后执行。见 [优先消息与热更协调](优先消息队列.md#七与热更协调的关系)。

## 5. 装载、构建、启动怎样接起来

### 5.1 Aix.Alc 仍然只管装载

装载规则见 [ServiceVM §3.2](ServiceVM.md#32-装载器需要保证什么)。[扫描](../Aix.Alc/src/Metadata.Scanner.cs)时一次读取部署目录内托管文件的内容，原始字节与声明一起保存；[装载计划](../Aix.Alc/src/AssemblyPlan.cs)只在指定快照中选取入口需要的版本，不再去原路径取第二份内容。默认环境中的平台程序集仍由运行时提供。

[AssemblyRegistry](../Aix.Alc/src/AssemblyRegistry.cs) 的 `Prepare` 接收新增、更新的绝对路径和删除的程序集简单名。未列出的条目直接沿用，列出的文件也只有同路径且字节相同时才复用。内部 `TryPublish` 校验完整依赖，提交时再次核对基线标识；两个候选即使代次相同，也不能互相代替。不发布就放弃，无须恢复旧文件。`ScanSnapshot` 只接受在册入口，独立扫描未登记文件仍用 `Scan`。

- 从“一个程序集一个上下文、全局按简单名找业务程序集”改为“一个装载环境一份解析清单、可容纳多个私有程序集”。`Aix.Alc` 不需要知道服务、Actor 或换版事务。
- 同一解析范围内拒绝冲突；不同私有范围可以各自装载同名库。共享依赖绑定到明确指定的那一份，私有依赖缺失不得悄悄转用宿主或另一代。
- 每一代固定依赖内容，包括之后才会首次使用的下行依赖。可从同一份只读内容分别装载多个实例。稳定部署路径上的文件被替换后，不能只凭原路径重新读取旧代依赖。
- `Unload()` 只是发起卸载。等旧调用栈退出，由本次仍运行的代码观察弱引用。提交后看旧代，取消后看候选代。

### 5.2 构建端与运行端共用什么，放哪个工程后定

现有 [Manifest.cs](../Aix.Hosting/src/Configs/Manifest.cs) 的 `libs/apps` 记录文件路径和节点选择，无法单独回答某个服务使用哪一份依赖。建议分清以下三种输入：

| 输入 | 谁产生 | 谁使用 |
|---|---|---|
| 正式产物描述 | `Aix.Dev` 配合 MSBuild（Microsoft Build Engine）从实际构建结果生成 | Hosting 核对版本、依赖和检查证据；Runtime 按描述创建服务；Alc 接收确定的装载清单 |
| 节点配置 | 部署方维护，随节点配置提供 | Hosting 选择节点、模式和适用产物，生成对应配置快照 |
| 启动计划 | 业务编排器根据节点信息执行后给出 | Hosting 补全依赖、计算累计权重和启动顺序，再交给服务管理逻辑执行 |

正式产物描述建议包含：入口、服务声明、私有和共享依赖、内容指纹、消息及状态格式版本、检查覆盖、适用的升级来源。构建端还要考虑常量、可选参数等已经编进调用方的值。业务声明和生成规则尚需逐项确定。

`aix build` 目前主要是[转发标准构建](../Aix.Cli/src/Commands/Build.cs#L127)，[Aix.Dev](../Aix.Dev/Aix.Dev.csproj) 还不是上述生成器。建议通过 `.targets` 接入，构建后核对实际交付内容。发版系统负责送文件；aix 负责核对和使用。缺少必要文件、指纹不符或所需检查没有证据，拒绝启动或换版，不污染现役。

**待讨论：`Aix.Artifacts` 是否独立。** 原构想是独立出轻量的格式、读写和通用校验，让 `Aix.Dev` 和线上组件共同引用。若合入 `Aix.Dev`，需要说明线上如何读取并校验同一格式，同时不必部署构建工具和编译器依赖。先确定共用代码和部署要求，再决定是否多一个工程。

### 5.3 Aix.Hosting 负责节点，业务编排不应反向依赖整个宿主

[Booter](../Aix.Hosting/src/Booting/Booter.cs) 从同一版内容发现服务和编排器；[编排器](../Aix.Hosting/src/Booting/Booter.Orchestrate.cs) 在独立环境中执行。启动顺序必须在发布业务服务名册前校验。后续调整职责时保留以下约束：

```text
读取节点配置和目标产物，核对完整性
  → 在可释放的编排环境中执行一次 IOrchestrator
  → 取回配置路径、kind、数量、依赖、权重等纯数据
  → 释放编排环境，绑定节点配置，补全依赖并排序
  → 登记服务描述和生效工厂，分别创建各实例的 ServiceVM
  → 确认实际就绪后开放对应入口
```

保留 [Demo 的编排写法](../Aix.Demo/src/Orchestrator.cs#L11)，包括 `s.Add<Agent>()` 和按节点模式选择服务。`IOrchestrator`、`Orchestration`、`ServiceList`、`ConfList` 等开发接口建议移到 `Aix.Service`；跨环境返回的计划只含约定数据，不传业务 `Type`、工厂或闭包。[StartupOrder](../Aix.Hosting/src/Booting/StartupOrder.cs) 仍在 Hosting，改读不含业务类型的描述。

内置管理服务若仍需先于业务装载启动，应由宿主先核对其自身产物、配置和权限，不能要求它依赖尚未完成的业务编排。

### 5.4 内置服务：先保留问题，不预定工程

原构想是 `Aix.Builtin` 和业务工程一样引用 `Aix.Service`，由宿主按描述创建。另一种选择是把确属节点管理的部分留在 `Aix.Hosting`。判断依据是它以什么身份运行、需要哪些权限、谁持有资源，而不是代码是否由框架开发者编写。

- [ServiceManager](../Aix.Hosting/src/Builtin/ServiceManager.cs#L23)：在 Windows 临时副本中保留 `List<ServiceEntry>` 时，编排器所在的业务环境仍能回收；另一个对照实验里，外部长期保存清单或包着清单的 `object[]` 都会留住定义 `ServiceEntry` 的 `Aix.Hosting`，仅保存字符串则不会。关键是对象来源和持有时间，不是数组本身。是否将编排移入管理服务、如何收紧 `InitRequest.Args` 仍待设计，需要保留发布前校验、配置生效时机及失败清理。不能把 `_started` 当成完整实例名册，也不能把 `Init` 已返回当成所有服务均已就绪。
- [AdminConsole](../Aix.Hosting/src/Builtin/AdminConsole.cs) 自己启停 [HttpServer](../Aix.Http/src/HttpServer.cs)。监听资源如何跨代交接与一次管理命令从哪一代装载是两个问题。
- 两者若继续继承私有 `ServiceBase`，同时又由 Hosting 直接 `new` 或泛型创建，就会使宿主重新绑定业务框架。决定是否独立前需要说明怎样消除这条依赖。不能以“内置服务永远不换”替代设计。

### 5.5 命令发现与真实部署

[Aix.Cli](../Aix.Cli/src/Aix.cs) 在启动扫描后发布命令描述和对应的快照标识。[NodeAssemblies](../Aix.Hosting/src/Booting/NodeAssemblies.cs) 拒绝将不同快照的命令与计划配对。[管理请求](../Aix.Hosting/src/Builtin/AdminConsole.cs) 一次取得[节点命令及计划](../Aix.Hosting/src/Builtin/NodeCommandScope.cs)，只在 `admin` 下选动作，交给[执行器](../Aix.Cmd/src/Runtime/Runner.cs)。单服务换代不会改变这份命令清单。节点整体换版时，需要在切换前准备好对应的新清单和计划。

- 工具命令在命令行进程执行；节点命令由明确的节点入口执行；业务管理命令在指定的管理环境中执行，或通过消息交给目标服务。执行中的命令也属于需要跟踪的工作。
- [Demo](../Aix.Demo/Aix.Demo.csproj#L14) 当前直接引用 Hosting。不只编排要改，[Player 命令](../Aix.Demo/src/Commands/Player.cs#L7) 的 `Parent = typeof(Admin)` 和 `Node.Name()` 也要提供不依赖宿主实现的写法。
- [Demo 部署脚本](../Aix.Demo/deploy.sh#L28) 当前把命令行程序、Hosting 及业务分别组装到根目录、`libs`、`apps`，按全局同名规则去重。要改为按装载范围组装并验证私有依赖。测试工程直接引用 Hosting 的装载结果不能代替真实 `aix server start` 的结果。

## 6. 共享数据、资源及检查职责

| 范围 | 建议分工 |
|---|---|
| 配置 | `Aix.Conf` 继续是通用库。宿主发布基础配置快照，业务侧绑定成自己的类型。核对 [Binder.ConvertValue](../Aix.Conf/src/Binder.cs#L89) 和 `Section.Extra`，不可把可写嵌套容器直接交给业务 |
| 日志 | `Aix.Logging`、`Aix.Serilog` 保留通用定位。跨环境前转换业务异常、模板参数与作用域，不让[异步输出队列](../Aix.Serilog/src/SerilogPipeline.cs#L20)长期持有业务对象。用队列积压和弱引用验证 |
| 消息协议 | 业务消息、类型映射和会缓存私有类型的编解码器随 ServiceVM 装载。MemoryPack 是可信数据的候选，不是已确定的唯一实现。见[共享格式化器对照](ServiceVM.md#evidence) |
| 共享数据 | Runtime 先提供通用的共享能力：带修订号的字节缓存、原子计数、只读快照。大型表的访问器在私有环境中绑定。频繁修改的复杂状态由一个服务负责，其他服务通过消息访问 |
| 长期资源 | Runtime 负责实例身份、代次、凭证、进行中操作登记和最终释放规则。具体网络、文件、数据库等组件持有真实资源并管理连续进度。业务侧保留协议及可交接的循环。不能把取消请求当成操作已经结束 |
| 声明和检查 | `Aix.Annos` 表达声明；`Aix.Hot` 统一定义规则；`Aix.Analyzer` 检查源码中可确定的问题；`Aix.Dev` 核对构建结果；运行组件验证真正的工作、状态、资源和退役结果。不是把 47 条规则都变成编译告警 |

候选阶段的生产写入、抢读连接和外部登记应由宿主能力限制，不能禁止正常业务持久化来代替。资源使用权检查和操作登记必须与代次切换同步；旧代迟到的释放不能关闭新代正在使用的资源。具体例子见 [共享数据](ServiceVM.md#shared) 和 [资源连续性](ServiceVM.md#resources)。

## 7. 换版由谁完成

| 环节 | 节点协调（建议 Hosting） | 单实例运行管理（Runtime） | 当代业务（Service） |
|---|---|---|---|
| 核对 | 选目标产物，确定受影响实例、工厂及必须共同生效的参与者 | 核对真实实例、当前代次、工作和资源 | 提供可支持的协议、状态及恢复能力 |
| 预装 | 跟踪所有参与者准备结果 | 创建候选环境，限制生产权限 | 构造、注入、建处理表、读取候选配置 |
| 等待 | 协调限制新入口，避免阻断旧调用链 | 跟踪在途工作、回调、资源操作及实例变化 | 完成旧工作，交出最后写入后的状态和进度 |
| 恢复 | 确认全部参与者就绪 | 验证资源接手条件 | 恢复必保状态，重建缓存及索引，校验结果 |
| 生效或取消 | 在相关入口关闭期间统一决定；未生效前失败则取消整组 | 一起切换入口、授权、登记和工厂，或恢复旧代 | 正式接手，或撤销候选准备并恢复旧循环 |
| 退役 | 分开报告业务生效和退役结果 | 解除引用，发起卸载并观察回收 | 结束所属工作，清理本代登记 |

例如 Agent 已准备好，Guild 恢复失败，任何候选都不能提前接单。取消后必须验证两个旧实例都能继续工作，并观察两个候选能否回收。若已经部分生效或产生外部写入，则保持受影响入口暂停，报告实际范围，不声称已整体回滚。详见 [ServiceVM.md §5](ServiceVM.md#switch)。

## 8. 目标目录草图

沿用每包一个顶层目录、包内 `src/` 与 `tests/` 的结构。`＋` 为建议新增，`～` 为调整职责或接口，`○` 为基本定位不变，`？` 为是否独立待定。目录是职责示意，不是要求创建空目录或一次性改完。

```text
aix/
├── ～ Aix.Core/                 双方共同使用的最小基础（暂名）
│      └── src/                  Service/ Messaging/ Execution/ Resources/ State/
├── ＋ Aix.Runtime/              宿主服务运行时
│      └── src/                  Actor/ Mailbox/ Services/ VM/ Messaging/
│                                Execution/ Resources/ Shared/ Reload/
├── ＋ Aix.Service/              业务开发和每代执行环境（暂名）
│      └── src/                  Service/ Messaging/ Dispatching/ State/
│                                Lifecycle/ Orchestration/ Configuration/
├── ～ Aix.Alc/                  元数据、按范围装载、卸载观察
├── ～ Aix.Hosting/              节点启停、编排计算、版本选择和协调
├── ？ Aix.Builtin/              内置服务是否独立，后议
├── ？ Aix.Artifacts/            产物描述是否从 Dev 独立，后议
├── ○ Aix.Annos/                 通用声明
├── ○ Aix.Utils/                 通用工具
├── ～ Aix.Conf/                  配置及快照隔离
├── ○ Aix.Logging/               通用日志抽象
├── ○ Aix.Serilog/               日志输出
├── ～ Aix.Hot/                   按新职责复核热更规则
├── ～ Aix.Analyzer/              源码检查
├── ～ Aix.Dev/                   构建检查、产物生成
├── ～ Aix.Cmd/                   命令声明、解析和执行
├── ～ Aix.Cli/                   命令发现范围及工具入口
├── ～ Aix.Demo/                  真实业务写法和部署例子
└── ＋ Aix.IntegrationTests/      建议独立验证跨工程行为
```

按暂名计算，现有 14 个主工程加 Runtime 和 Service 为 16 个；两个待定工程若都独立则为 18 个。测试工程不计入。**数量不是目标。** 以后若具体驱动、协议实现或共享组件需要独立依赖、发布或复用，再按实际需要拆包。

## 9. 建议推进顺序

按 [ServiceVM.md §11](ServiceVM.md#next) 的验证目标拆小步。每一步都要有能通过的用例和故意失败的对照，独立构建、测试和审查。不要先把整个目录树建完，也不为过渡保留两套生产调用路径。

| 顺序 | 本步解决的问题 | 怎么知道做对了 |
|---|---|---|
| 1 | 先讨论 `Identity`、服务地址、`Reference` 和实例名册的归属，确定第一组共享类型。用最小测试验证私有装载 | 同一文件装入两套环境，共享类型相同，业务类型和静态字段独立；错误共享或缺失私有依赖能被发现 |
| 2 | 从现有 Core 分离 Runtime 与当代业务入口。用 Demo 的 Agent 和 Counter 建立真实双向调用 | 两个真实服务分属不同环境，`Send`、`Request`、回复、错误、优先级、超时和迟到消息都有确定结果。另测同一 `kind` 两实例 |
| 3 | 在原 Actor 上完整切换一次，再故意让候选恢复失败一次 | 成功时地址和邮箱保留、已排队的兼容请求由新版处理，新建及重启不复活旧版；失败时旧版可继续服务。分别验证旧代和候选代回收 |
| 4 | 补齐正式产物生成、节点编排、内置服务与命令执行 | 用真实部署目录启动，对照新服和升级后的代码、配置及结果。篡改文件、漏依赖、候选污染现役首次解析都能被发现 |
| 5 | 验证复杂状态、后台工作、共享数据与资源 | 旧回调不改新版、候选不污染旧状态；长连接、半包、待发数据和超时命令有明确结果，旧凭证失效 |
| 6 | 多实例共同生效、框架自身交接与生产条件 | 第二个候选失败时第一个不能抢先接单；在目标 Linux 环境连续成功和取消多轮，比较停顿、分配、内存峰值、积压和回收趋势 |

**下次建议从一个具体问题开始：** 当前 `Identity` 既表示地址的一部分，又负责分配编号；`Reference` 既是业务调用入口，又保存进程级 Actor 登记。拆开这两组职责后，看看目标 Core 到底需要留下哪些类型，再定第一笔代码改动。`Aix.Artifacts` 和 `Aix.Builtin` 的取舍不必阻塞这一步。
