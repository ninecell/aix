// 列出换版前需要明确的状态、资源和操作处理方式。
// 说明：仅凭字段类型或初始化代码无法推断这些约定。

namespace Aix.Hot;

public static partial class Rules
{
    // 声明-01：明确换版时哪些实例数据要迁移、重读、重建或丢弃。
    // 注意：全量迁移可能覆盖新配置，全部丢弃又可能漏掉待写数据。
    // 说明：需要重建的索引或缓存应在恢复查询前准备好。
    internal static readonly Rule StateLifetime = new(
        "AIX_HOT_STATE_LIFETIME",
        "Unclear state lifetime",
        "Specify which values to migrate, reload from configuration, rebuild or discard.",
        "Reloading can lose pending changes or overwrite new configuration with old values.",
        Severity.Attention,
        Stage.Compile);

    // 声明-01：区分每版可重建的静态缓存和跨版必须连续的值。
    // 注意：readonly 引用指向的对象仍可改变。即使停止标志声明为 volatile，修改新版的字段也不会通知读取旧版字段的任务。
    internal static readonly Rule StaticState = new(
        "AIX_HOT_STATIC_STATE",
        "Version-specific static state",
        "Separate per-version caches from persistent values and signal the original worker when stopping it.",
        "A new static field can reset a counter or leave an old worker running on a different flag.",
        Severity.Attention,
        Stage.Compile);

    // 声明-02：明确新实例的构造参数来源和依赖注入顺序。
    // 注意：调用无参构造函数不代表实例已恢复。子对象、配置和上下文就绪后才能使用新实例。
    internal static readonly Rule InstanceRestoration = new(
        "AIX_HOT_INSTANCE_RESTORATION",
        "Instance requires restoration",
        "Identify constructor inputs and restore required dependencies before exposing the instance.",
        "A newly constructed object can lack the context or dependencies needed to serve requests.",
        Severity.Attention,
        Stage.Compile | Stage.PreReload | Stage.Reload);

    // 声明-02：区分只执行一次的启动操作、每个实例的恢复操作和每版都要做的登记。
    // 注意：重复初始化可能重复发奖，完全跳过又可能漏掉绑定。准备失败时应能撤销已完成的登记。
    internal static readonly Rule InitializationScope = new(
        "AIX_HOT_INITIALIZATION_SCOPE",
        "Initialization has multiple lifetimes",
        "Separate one-time startup actions from instance restoration and reversible registration.",
        "Repeating startup can duplicate side effects while skipping it can leave required bindings missing.",
        Severity.Attention,
        Stage.Compile | Stage.PreReload);

    // 声明-03：明确如何转换旧数据，包括嵌套成员、缺失值和已删除的值。
    // 注意：成员改名、单位变化、枚举重编号或默认含义改变后，类型相同也可能读错旧值。
    internal static readonly Rule StateConversion = new(
        "AIX_HOT_STATE_CONVERSION",
        "State needs a conversion policy",
        "Define how to map old members, convert values and handle missing or removed data.",
        "An assignment can succeed while changing the meaning of a stored value.",
        Severity.Attention,
        Stage.Build | Stage.PreReload);

    // 声明-04：明确迁移时哪些引用必须指向同一对象，哪些允许复制。
    // 注意：拆开共享对象会让更新只对一方可见，值相同的独立对象也不能误合并。跨模块可按稳定标识重连。
    internal static readonly Rule ReferenceIdentity = new(
        "AIX_HOT_REFERENCE_IDENTITY",
        "Shared or distinct object identity",
        "Preserve required aliases and keep distinct objects separate even when their values match.",
        "Splitting a shared object or merging independent objects changes which updates are visible.",
        Severity.Attention,
        Stage.Compile | Stage.Reload);

    // 声明-05：明确谁负责资源和周期任务、要保留哪些进度，以及中断后如何恢复。
    // 说明：连接能否短暂中断、定时器错过到期时间是否补做，都不能从句柄类型推断。
    internal static readonly Rule ContinuityPolicy = new(
        "AIX_HOT_CONTINUITY_POLICY",
        "Resource continuity requirements",
        "Define ownership, progress, allowed interruptions and recovery for the resource or scheduled work.",
        "Reopening a resource or restarting a timer can lose progress or repeat completed work.",
        Severity.Attention,
        Stage.Compile | Stage.Runtime | Stage.PreReload);

    // 声明-05：约定外部操作结果未知时如何查询、去重或补偿。
    // 注意：超时不代表写入失败。若不能安全重试，应等未完成的操作结束后再换版。
    internal static readonly Rule ExternalOperationPolicy = new(
        "AIX_HOT_EXTERNAL_OPERATION_POLICY",
        "External operation needs a recovery policy",
        "Specify how to confirm, deduplicate or compensate an external operation before retrying it.",
        "Retrying an unconfirmed operation can duplicate a payment or a reward.",
        Severity.Attention,
        Stage.Compile | Stage.Runtime | Stage.PreReload);
}
