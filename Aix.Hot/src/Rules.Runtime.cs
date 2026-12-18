// 运行现场决定能否切换。
// 等待中的条件要再次核实，提交后的回收问题不能当作尚可取消的准备失败。

namespace Aix.Hot;

public static partial class Rules
{
    // 运行-01：取得名单后仍可能创建、退出或重启实例，旧快照会漏掉新实例或让已退出的实例复活。
    // 跟踪名单变化并核对实际实例，不能只比较可复用的逻辑名称。
    internal static readonly Rule ParticipantChanged = new(
        Id: "AIX_HOT_PARTICIPANT_CHANGED",
        Title: "Reload participants have changed",
        Message: "Reconcile created, stopped and restarted instances before committing the reload.",
        Impact: "An outdated participant list can miss a live instance or restore one that has already stopped.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-01：跨模块操作只完成了一半时，分别取状态可能得到已扣款却未入账的两份记录。
    // 等整笔操作完成，或保留双方都能核对的未完成进度，再确定迁移时点。
    internal static readonly Rule IncompleteOperation = new(
        Id: "AIX_HOT_INCOMPLETE_OPERATION",
        Title: "Operation spans multiple participants",
        Message: "Complete the operation or preserve its pending progress consistently across participants.",
        Impact: "Independent snapshots can omit or duplicate part of the same operation.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-02：邮箱暂时为空、回信到达或发出取消都不表示回调及其后续任务已经结束。
    // 限制新增工作，保留必要的回信通道；确认最后一次旧写入已结束或进度已交接，才允许切换。
    internal static readonly Rule PendingWork = new(
        Id: "AIX_HOT_PENDING_WORK",
        Title: "Old work has not finished",
        Message: "Wait for callbacks and their follow-up work to finish or transfer their progress before switching.",
        Impact: "A late callback can update only the shared part of an operation and leave other changes on the old instance.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-02：占住邮箱、执行线程或锁，又等待只能借助它完成的旧工作，会使换版无法继续。
    // 先让出完成工作所需的执行机会，再从不阻塞它的位置确认结束。
    internal static readonly Rule BlockedCompletion = new(
        Id: "AIX_HOT_BLOCKED_COMPLETION",
        Title: "Reload blocks the work it awaits",
        Message: "Release the mailbox, thread or lock needed by the pending work before waiting for it.",
        Impact: "The old work cannot complete while the reload holds the resource it needs.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-03：声明类型相同不代表内部安全。空字典仍有比较器，延迟查询和 Lazy 可能保存旧委托。
    // 还要核对完成任务的状态、异常、执行上下文和反射缓存。无法确认时不要直接共享，改用重建或转换。
    internal static readonly Rule HiddenReference = new(
        Id: "AIX_HOT_HIDDEN_REFERENCE",
        Title: "Object may retain old code or data",
        Message: "Check the actual objects, callbacks and captured context before reusing this value.",
        Impact: "Even an empty container or completed task can retain an old instance, method or exception.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.PreReload | Stage.Reload);

    // 运行-03：确认保留对象仍强引用必须退役的实例、类型或代码时，原样共享就无法卸载旧版。
    // 解除引用、用新版对象重新绑定或独立重建；都做不到就拒绝这种保留方式。
    internal static readonly Rule RetainedReference = new(
        Id: "AIX_HOT_RETAINED_REFERENCE",
        Title: "Retained object holds a retiring version",
        Message: "Remove or rebind the reference, or rebuild the object instead of sharing it across versions.",
        Impact: "The retained reference keeps the old assembly reachable after the switch.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 运行-03：换比较器时，原先不同的键可能变为相等，直接覆盖会丢掉一条记录。
    // 保留原比较语义，或提供明确的冲突处理规则；遇到未处理的键冲突必须拒绝迁移。
    internal static readonly Rule KeyCollision = new(
        Id: "AIX_HOT_KEY_COLLISION",
        Title: "Unresolved key collision during migration",
        Message: "Preserve the original key comparison or explicitly resolve collisions before rebuilding the collection.",
        Impact: "Distinct entries can collapse into a single entry under the new comparison rules.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-04：共享可变数据时，新旧写入者各用一把锁不能互斥，旧等锁者也可能稍后恢复写入。
    // 交出写入权前先结束旧写入，或让所有访问者遵守同一套同步规则。
    internal static readonly Rule UnsynchronizedAccess = new(
        Id: "AIX_HOT_UNSYNCHRONIZED_ACCESS",
        Title: "Unsynchronized access to shared state",
        Message: "Drain old accesses and waiters, or synchronize all readers and writers across versions.",
        Impact: "Independent locks can expose partial updates to readers or let writers overwrite each other's changes.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-05：保留了句柄不等于保留了进度。流中读走的半包、解码状态、文件位置或待发数据可能只在旧对象中。
    // 交接前核实未完成读写、缓冲和恢复位置；不能满足已约定的连续性时不要放弃原资源。
    internal static readonly Rule LostResourceProgress = new(
        Id: "AIX_HOT_LOST_RESOURCE_PROGRESS",
        Title: "Resource handover cannot preserve required progress",
        Message: "Preserve pending data, protocol state and positions before releasing the original resource.",
        Impact: "The replacement can lose part of a message, repeat a write or interrupt an established session.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-05：其他平台的成功实验不能保证目标环境支持同样的交接。独占资源释放后，重开失败还可能无法退回。
    // 在释放前验证目标平台上的接管和失败恢复；缺少约定所需的保证时拒绝交接。
    internal static readonly Rule UnsafeResourceHandover = new(
        Id: "AIX_HOT_UNSAFE_RESOURCE_HANDOVER",
        Title: "Required handover guarantees are missing",
        Message: "Verify takeover and required recovery on the target platform before releasing the resource.",
        Impact: "A failed takeover can leave neither version able to resume service.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 运行-05：换版时定时器可能已到期或已排队，直接重设完整周期会漏执行、重复执行或推迟执行。
    // 核对下一次到期时间和已触发的次数，按约定决定补做、跳过还是继续等待。
    internal static readonly Rule TimerProgress = new(
        Id: "AIX_HOT_TIMER_PROGRESS",
        Title: "Timer may expire during reload",
        Message: "Reconcile the next deadline and pending callbacks with the timer's missed-execution policy.",
        Impact: "Restarting the full interval can delay, skip or duplicate scheduled work.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-06：实例、处理表、类型登记和工厂若在不同时刻对外生效，请求会混用两版代码。
    // 确认所有参与者都已准备好，对外可见的版本选择一致后再恢复接单。
    internal static readonly Rule MixedVersions = new(
        Id: "AIX_HOT_MIXED_VERSIONS",
        Title: "Inconsistent version selection",
        Message: "Keep affected requests paused until instances, handlers, registrations and factories agree on the version.",
        Impact: "A single request can execute incompatible parts of different versions.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-06：负责换版或等待进程退出的旧方法若等自己先退场，就永远无法完成交接。
    // 先把后续协调和卸载检查交给本次仍能运行的代码，让旧调用返回。
    internal static readonly Rule CoordinatorSelfWait = new(
        Id: "AIX_HOT_COORDINATOR_SELF_WAIT",
        Title: "Reload coordinator waits for its own retirement",
        Message: "Hand off the remaining steps and let the retiring coordinator return before checking its release.",
        Impact: "The waiting coordinator itself prevents completion of the reload.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 运行-07：准备失败后只丢弃候选对象，可能残留登记、工作或占用的资源。部分提交也不等于已回滚。
    // 撤销已完成的准备动作并验证旧版能继续服务；无法确认时保持受影响入口暂停，报告实际生效范围。
    internal static readonly Rule UnverifiedRecovery = new(
        Id: "AIX_HOT_UNVERIFIED_RECOVERY",
        Title: "Recovery has not been verified",
        Message: "Keep affected requests paused and verify the active version and resource ownership before resuming.",
        Impact: "Reporting a rollback too early can expose a partially switched or unavailable service.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-07：外部请求已发出但结果未知，若没有去重或补偿依据就重试，可能重复扣款或发奖。
    // 先查明结果，或使用已验证的去重、补偿流程，禁止盲目重试。
    internal static readonly Rule UnsafeRetry = new(
        Id: "AIX_HOT_UNSAFE_RETRY",
        Title: "Unsafe retry after an unconfirmed write",
        Message: "Confirm the outcome or use a verified deduplication or compensation mechanism before retrying.",
        Impact: "A timed-out write may already have taken effect and can be applied twice.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-08：提交后旧版、取消后候选版都可能被计划缓存、类型表或失败工单留住。请求卸载不等于已回收。
    // 清理退役版的登记并用弱引用观察；超期追查持有者，单独报告，不因此倒回已生效的业务。
    internal static readonly Rule RetirementPending = new(
        Id: "AIX_HOT_RETIREMENT_PENDING",
        Title: "Reclamation of the retired version has not been observed",
        Message: "Check retired registrations, cached migration plans and completed operations for remaining references.",
        Impact: "Repeated reloads can accumulate old versions even when the current version works correctly.",
        Severity: Severity.Attention,
        Stages: Stage.PostReload);
}
