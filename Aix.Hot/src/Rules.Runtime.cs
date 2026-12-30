// 列出换版时对实例、任务、资源和版本回收的要求。
// 注意：等待结束后需重新核实切换条件，提交后的回收问题不能当作准备失败处理。

namespace Aix.Hot;

public static partial class Rules
{
    // 运行-01：提交前应核对参与换版的实例是否新增、退出或重启。
    // 注意：逻辑名称可以复用，只看旧名单可能漏掉新实例或恢复已退出的实例。
    internal static readonly Rule ParticipantChanged = new(
        Id: "AIX_HOT_PARTICIPANT_CHANGED",
        Title: "Reload participants have changed",
        Message: "Reconcile created, stopped and restarted instances before committing the reload.",
        Impact: "An outdated participant list can miss a live instance or restore one that has already stopped.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-01：跨模块操作应在完成后再迁移，或让各方一致保留未完成的进度。
    // 说明：转账途中分别读取两边的状态，可能只记录扣款而漏掉入账。
    internal static readonly Rule IncompleteOperation = new(
        Id: "AIX_HOT_INCOMPLETE_OPERATION",
        Title: "Operation spans multiple participants",
        Message: "Complete the operation or preserve its pending progress consistently across participants.",
        Impact: "Independent snapshots can omit or duplicate part of the same operation.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-02：切换前应确认旧回调和后续任务已完成或已交接进度。
    // 注意：消息队列暂时为空、收到回信或发出取消请求都不能证明任务已结束。暂停接收新请求时仍要允许处理已有请求的回信。
    internal static readonly Rule PendingWork = new(
        Id: "AIX_HOT_PENDING_WORK",
        Title: "Old work has not finished",
        Message: "Wait for callbacks and their follow-up work to finish or transfer their progress before switching.",
        Impact: "A late callback can update only the shared part of an operation and leave other changes on the old instance.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-02：等待旧任务完成前，必须让出任务所需的邮箱、线程或锁。
    // 说明：如果任务要等邮箱处理回信才能完成，换版流程占用同一邮箱等待该任务就会造成死锁。
    internal static readonly Rule BlockedCompletion = new(
        Id: "AIX_HOT_BLOCKED_COMPLETION",
        Title: "Reload blocks the work it awaits",
        Message: "Release the mailbox, thread or lock needed by the pending work before waiting for it.",
        Impact: "The old work cannot complete while the reload holds the resource it needs.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-03：复用对象前应核实内部是否还引用旧代码或数据。
    // 注意：空字典的比较器、延迟查询、Lazy、已完成任务的异常和上下文、反射缓存都可能保留引用。无法确认时应重建或转换。
    internal static readonly Rule HiddenReference = new(
        Id: "AIX_HOT_HIDDEN_REFERENCE",
        Title: "Object may retain old code or data",
        Message: "Check the actual objects, callbacks and captured context before reusing this value.",
        Impact: "Even an empty container or completed task can retain an old instance, method or exception.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.PreReload | Stage.Reload);

    // 运行-03：对象仍强引用待卸载的实例、类型或代码时，禁止直接复用该对象。
    // 说明：应解除引用、重新绑定到新版对象或独立重建，否则旧版无法卸载。
    internal static readonly Rule RetainedReference = new(
        Id: "AIX_HOT_RETAINED_REFERENCE",
        Title: "Retained object holds a retiring version",
        Message: "Remove or rebind the reference, or rebuild the object instead of sharing it across versions.",
        Impact: "The retained reference keeps the old assembly reachable after the switch.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 运行-03：迁移集合遇到键冲突时，禁止未经处理就覆盖已有条目。
    // 注意：更换比较器可能让不同的键变得相等。应保留原比较规则或明确如何处理冲突。
    internal static readonly Rule KeyCollision = new(
        Id: "AIX_HOT_KEY_COLLISION",
        Title: "Unresolved key collision during migration",
        Message: "Preserve the original key comparison or explicitly resolve collisions before rebuilding the collection.",
        Impact: "Distinct entries can collapse into a single entry under the new comparison rules.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-04：禁止新旧两版在没有统一同步措施时并发读写共享数据。
    // 注意：新旧版本各自加锁不能防止同时写入。等待旧版停止访问时，还要算上正在等锁的任务。
    internal static readonly Rule UnsynchronizedAccess = new(
        Id: "AIX_HOT_UNSYNCHRONIZED_ACCESS",
        Title: "Unsynchronized access to shared state",
        Message: "Drain old accesses and waiters, or synchronize all readers and writers across versions.",
        Impact: "Independent locks can expose partial updates to readers or let writers overwrite each other's changes.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-05：交接资源时必须保留约定的读写进度和缓冲数据。
    // 注意：仅保留句柄可能丢失半条消息、解码状态、文件位置或待发数据。无法保留所需进度时不能放弃原资源。
    internal static readonly Rule LostResourceProgress = new(
        Id: "AIX_HOT_LOST_RESOURCE_PROGRESS",
        Title: "Resource handover cannot preserve required progress",
        Message: "Preserve pending data, protocol state and positions before releasing the original resource.",
        Impact: "The replacement can lose part of a message, repeat a write or interrupt an established session.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-05：释放资源前必须确认目标平台支持接管和所需的失败恢复。
    // 注意：其他平台的成功经验不能代替验证。独占资源一旦释放，重开失败时可能无法恢复。
    internal static readonly Rule UnsafeResourceHandover = new(
        Id: "AIX_HOT_UNSAFE_RESOURCE_HANDOVER",
        Title: "Required handover guarantees are missing",
        Message: "Verify takeover and required recovery on the target platform before releasing the resource.",
        Impact: "A failed takeover can leave neither version able to resume service.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 运行-05：换版时应按约定处理已经到期或排队的定时任务。
    // 说明：应核对下次到期时间和已触发次数，再决定补做、跳过还是等待。直接重置周期可能漏执行或重复执行。
    internal static readonly Rule TimerProgress = new(
        Id: "AIX_HOT_TIMER_PROGRESS",
        Title: "Timer may expire during reload",
        Message: "Reconcile the next deadline and pending callbacks with the timer's missed-execution policy.",
        Impact: "Restarting the full interval can delay, skip or duplicate scheduled work.",
        Severity: Severity.Attention,
        Stages: Stage.Reload);

    // 运行-06：恢复请求处理前，实例、处理程序、类型登记和工厂必须指向一致的版本。
    // 注意：各部分分批对外生效会让同一请求混用两版代码。
    internal static readonly Rule MixedVersions = new(
        Id: "AIX_HOT_MIXED_VERSIONS",
        Title: "Inconsistent version selection",
        Message: "Keep affected requests paused until instances, handlers, registrations and factories agree on the version.",
        Impact: "A single request can execute incompatible parts of different versions.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-06：禁止换版协调逻辑等待自己退出或卸载。
    // 说明：应把后续协调和卸载检查交给仍能运行的代码，让旧调用先返回。
    internal static readonly Rule CoordinatorSelfWait = new(
        Id: "AIX_HOT_COORDINATOR_SELF_WAIT",
        Title: "Reload coordinator waits for its own retirement",
        Message: "Hand off the remaining steps and let the retiring coordinator return before checking its release.",
        Impact: "The waiting coordinator itself prevents completion of the reload.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 运行-07：换版失败后必须确认实际生效的版本和资源归属，再恢复请求处理。
    // 注意：丢弃候选对象不会自动撤销登记和任务。应清理已完成的准备工作，无法确认恢复时保持暂停并报告影响范围。
    internal static readonly Rule UnverifiedRecovery = new(
        Id: "AIX_HOT_UNVERIFIED_RECOVERY",
        Title: "Recovery has not been verified",
        Message: "Keep affected requests paused and verify the active version and resource ownership before resuming.",
        Impact: "Reporting a rollback too early can expose a partially switched or unavailable service.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-07：外部写入结果未知时，禁止在无法去重或补偿的情况下重试。
    // 说明：应先查明结果，或使用已验证的去重、补偿流程，避免重复扣款或发奖。
    internal static readonly Rule UnsafeRetry = new(
        Id: "AIX_HOT_UNSAFE_RETRY",
        Title: "Unsafe retry after an unconfirmed write",
        Message: "Confirm the outcome or use a verified deduplication or compensation mechanism before retrying.",
        Impact: "A timed-out write may already have taken effect and can be applied twice.",
        Severity: Severity.Forbidden,
        Stages: Stage.Reload);

    // 运行-08：提交后应确认旧版已回收，取消后应确认候选版已回收。
    // 注意：请求卸载不等于已回收。应清理登记并用弱引用观察，超时再追查缓存等持有者，单独报告而不回滚已生效的业务。
    internal static readonly Rule RetirementPending = new(
        Id: "AIX_HOT_RETIREMENT_PENDING",
        Title: "Reclamation of the retired version has not been observed",
        Message: "Check retired registrations, cached migration plans and completed operations for remaining references.",
        Impact: "Repeated reloads can accumulate old versions even when the current version works correctly.",
        Severity: Severity.Attention,
        Stages: Stage.PostReload);
}
