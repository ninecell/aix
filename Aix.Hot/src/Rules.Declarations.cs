// 仅凭字段类型或初始化代码看不出业务意图。这些规则指出需要解释或验证的地方。

namespace Aix.Hot;

public static partial class Rules
{
    // 声明-01：实例字段和属性可能是运行状态、配置或可重算的索引。全迁会覆盖新配置，全丢会漏掉待写数据。
    // 说明每项是延续、重读、重建还是丢弃；缓存重建后再放开查询。
    internal static readonly Rule StateLifetime = new(
        Id: "AIX_HOT_STATE_LIFETIME",
        Title: "Unclear state lifetime",
        Message: "Specify which values to migrate, reload from configuration, rebuild or discard.",
        Impact: "Reloading can lose pending changes or overwrite new configuration with old values.",
        Severity: Severity.Attention,
        Stages: Stage.Compile);

    // 声明-01：静态字段属于各版类型，readonly 不会冻结内部数据，volatile 也不会让两版共享一个标志。
    // 区分每版可重建的缓存与跨版连续的序号。停止旧循环时要通知它真正读取的那份状态。
    internal static readonly Rule StaticState = new(
        Id: "AIX_HOT_STATIC_STATE",
        Title: "Version-specific static state",
        Message: "Separate per-version caches from persistent values and signal the original worker when stopping it.",
        Impact: "A new static field can reset a counter or leave an old worker running on a different flag.",
        Severity: Severity.Attention,
        Stages: Stage.Compile);

    // 声明-02：带参构造所需的值未必能从旧对象取回，补空构造也不能恢复运行环境。
    // 明确参数来源和构造后的注入顺序，等子对象、配置和上下文准备好再使用新实例。
    internal static readonly Rule InstanceRestoration = new(
        Id: "AIX_HOT_INSTANCE_RESTORATION",
        Title: "Instance requires restoration",
        Message: "Identify constructor inputs and restore required dependencies before exposing the instance.",
        Impact: "A newly constructed object can lack the context or dependencies needed to serve requests.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.PreReload | Stage.Reload);

    // 声明-02：重跑整个 Init 可能重复发奖或登记，完全跳过又可能漏掉每版需要的绑定。
    // 区分首次启动、每实例恢复和每版登记，明确准备失败时如何撤销已完成的登记。
    internal static readonly Rule InitializationScope = new(
        Id: "AIX_HOT_INITIALIZATION_SCOPE",
        Title: "Initialization has multiple lifetimes",
        Message: "Separate one-time startup actions from instance restoration and reversible registration.",
        Impact: "Repeating startup can duplicate side effects while skipping it can leave required bindings missing.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.PreReload);

    // 声明-03：成员改名、单位改变、枚举重编号或缺省含义改变时，类型相同也可能读错旧值。
    // 说明新版接受哪些旧格式，如何转换嵌套成员、补缺值以及处理被删除的值。
    internal static readonly Rule StateConversion = new(
        Id: "AIX_HOT_STATE_CONVERSION",
        Title: "State needs a conversion policy",
        Message: "Define how to map old members, convert values and handle missing or removed data.",
        Impact: "An assignment can succeed while changing the meaning of a stored value.",
        Severity: Severity.Attention,
        Stages: Stage.Build | Stage.PreReload);

    // 声明-04：装备和背包可能引用同一物品，拆成两份后扣耐久只会改一边；等值的两件物品也不能误合并。
    // 明确哪些引用必须保持同一身份、哪些允许复制，跨模块引用可按稳定标识重连。
    internal static readonly Rule ReferenceIdentity = new(
        Id: "AIX_HOT_REFERENCE_IDENTITY",
        Title: "Shared or distinct object identity",
        Message: "Preserve required aliases and keep distinct objects separate even when their values match.",
        Impact: "Splitting a shared object or merging independent objects changes which updates are visible.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Reload);

    // 声明-05：连接能否短断、定时器错过到期点是否补做，不能从句柄类型推断。
    // 为资源和周期工作明确所有者、进度、可接受的中断以及取消后如何恢复。
    internal static readonly Rule ContinuityPolicy = new(
        Id: "AIX_HOT_CONTINUITY_POLICY",
        Title: "Resource continuity requirements",
        Message: "Define ownership, progress, allowed interruptions and recovery for the resource or scheduled work.",
        Impact: "Reopening a resource or restarting a timer can lose progress or repeat completed work.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Runtime | Stage.PreReload);

    // 声明-05：外部写入超时只说明没收到结果，旧版可能已经完成写入。
    // 明确如何查询结果、按业务编号去重或补偿，不能安全重试时避开未完成操作换版。
    internal static readonly Rule ExternalOperationPolicy = new(
        Id: "AIX_HOT_EXTERNAL_OPERATION_POLICY",
        Title: "External operation needs a recovery policy",
        Message: "Specify how to confirm, deduplicate or compensate an external operation before retrying it.",
        Impact: "Retrying an unconfirmed operation can duplicate a payment or a reward.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Runtime | Stage.PreReload);
}
