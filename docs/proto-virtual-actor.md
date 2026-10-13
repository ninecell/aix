# Proto.Actor 为什么只在 Cluster 中提供 virtual actor

> 技术分析备忘；描述当前 fork 的行为，不替 Aix 决定最终接口。

**关键差别是寻址方式，不是 actor 所在机器的数量。** 普通 actor 先创建实例，再用返回的 PID（Process ID，进程标识）给这个实例发消息。virtual actor（Proto.Actor 也称 grain）则先有稳定的 kind + identity：调用方按这个身份发请求，Cluster 负责找到现有实例；没有实例时按需创建，再将请求送到实例的 PID。实例可以消失，但调用方不必长期持有它的 PID。

Proto.Actor 将这项能力放在 Cluster，是因为它需要一整套身份查找、实例创建及终止后更新映射的机制；Actor 核心只管理已创建的进程，Remote 负责把消息送到指定地址，也允许显式在远端创建 actor，二者都不提供 Cluster 的按身份定位与按需激活语义。被 Cluster 激活的实例本身仍是普通 actor。这里的“Cluster”**不要求多台机器**：项目提供单节点 provider 和 lookup，也能在一台机器上使用相同的身份模型。

因此，“所有 actor 都能按需创建”不是 Proto.Actor 当前的默认语义。给普通 actor 起名字、给它设置空闲超时，也不会自动让这个名字具备终止后重新激活的能力。并且，virtual actor 的按需激活不等于默认会自动在空闲时回收；空闲停止需要另行配置。把每个临时 actor 都纳入稳定身份管理在架构上可以做到，但会让只需创建一次、持有 PID 使用的 actor 也承担身份登记和重新定位的规则。这是框架选择，不是本地 actor 的技术限制。

**对 Aix 的启示：**业务层可以统一提供按稳定身份调用的体验，让单节点成为一种配置；不必因此把 Proto.Actor 底层每个临时 actor 都改成 grain。具体哪些业务对象采用稳定身份，仍应随 Aix.Core 的接口设计确定。

## 依据（当前 fork）

- `../protoactor/Terminology.md:8-24`：项目对 virtual actor、Remote、Cluster 的定义。
- `../protoactor/src/Proto.Actor/Context/RootContext.cs:76-96`、`../protoactor/src/Proto.Actor/Process/ProcessRegistry.cs:49-59`：普通 actor 显式创建；本地 PID 找不到进程时进入 dead letters。
- `../protoactor/src/Proto.Cluster/Cluster.cs:275-295`、`../protoactor/src/Proto.Cluster/Identity/IIdentityLookup.cs:13-34`：按身份查找或激活，终止后移除 PID 映射。
- `../protoactor/src/Proto.Cluster/Partition/PartitionActivationLifecycle.cs:165-181`：激活时仍通过 `Spawn` 创建 actor，再记录身份与 PID 的对应关系。
- `../protoactor/src/Proto.Remote/IRemoteExtensions.cs:17-53`：Remote 的远端创建需要显式提供地址与 kind。
- `../protoactor/src/Proto.Cluster/SingleNode/SingleNodeProvider.cs:12-36`、`../protoactor/src/Proto.Cluster/SingleNode/SingleNodeLookup.cs:97-108`：单节点也可运行 Cluster 的身份查找机制。
- `../protoactor/src/Proto.Actor/Context/PassivationContextDecorator.cs:8-39`：空闲停止是可选机制，并非每个 grain 的默认行为。
