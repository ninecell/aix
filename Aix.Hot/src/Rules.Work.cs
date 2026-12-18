// 跟踪可能在调用结束后继续执行的工作和资源，
// 区分需要核查的入口与已经失管的工作。

namespace Aix.Hot;

public static partial class Rules
{
    // 管理-01：Task.Run 启动的任务可能在调用者返回后继续运行。
    // 换版时若任务还没结束，旧代码可能继续修改共享数据，也可能阻止旧程序集卸载。
    // 短期任务应等待完成；长期任务要明确由谁跟踪、停止并确认退出。
    // 仅凭 Task.Run 调用无法判断任务是否已受管理，因此只提示检查。
    internal static readonly Rule TaskRun = new(
        Id: "AIX_HOT_TASK_RUN",
        Title: "Direct Task.Run reference",
        Message: "Ensure the task is awaited or managed throughout its lifetime.",
        Impact: "An unfinished task may continue executing old code, modify shared state or prevent the old assembly from unloading.",
        Severity: Severity.Attention,
        Stages: Stage.Compile);

    // 管理-01：丢弃任务、async void、线程池回调或独立线程都可能让调用者先返回，旧版工作仍在继续。
    // 核对谁启动、属于哪一版、由谁等待或接管。已由 TaskRun 提示的同一入口不重复提示。
    internal static readonly Rule DetachedWork = new(
        Id: "AIX_HOT_DETACHED_WORK",
        Title: "Work may outlive its caller",
        Message: "Await completion or register the creator, owning version and who will stop and observe the work.",
        Impact: "Returning from the caller does not guarantee that old code has stopped accessing state.",
        Severity: Severity.Attention,
        Stages: Stage.Compile);

    // 管理-01：已确认工作可跨过切换继续运行，却没人能等它结束或接手，框架无法确认最后一次旧写入。
    // 不允许在这种情况下交接；让调用链等待完成，或由能确认退出的所有者接管。
    internal static readonly Rule UnownedWork = new(
        Id: "AIX_HOT_UNOWNED_WORK",
        Title: "Untracked work can cross the reload boundary",
        Message: "Finish the work or assign an owner that can confirm completion before switching versions.",
        Impact: "Untracked work can write to retired state or keep the old assembly alive indefinitely.",
        Severity: Severity.Forbidden,
        Stages: Stage.Runtime | Stage.PreReload | Stage.Reload);

    // 管理-02：事件、取消回调、定时器和工厂可能由别的模块长期持有，静态委托也会引用旧代码。
    // 保存本次登记的身份，先停止再次调度，再等已开始的调用结束。不能按同名项误删新版登记。
    internal static readonly Rule CallbackRegistration = new(
        Id: "AIX_HOT_CALLBACK_REGISTRATION",
        Title: "Callback retained outside its owner",
        Message: "Track each registration, revoke that exact registration and wait for active callbacks to finish.",
        Impact: "An old callback can run after the switch or remain registered alongside its replacement.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Runtime);

    // 管理-03：连接、文件、数据库会话和原生句柄的外层对象变了，底层资源可能还是同一个。
    // 明确谁负责读写和最终释放，分别管理正在执行的操作与只在内存里的进度。
    internal static readonly Rule ResourceOwnership = new(
        Id: "AIX_HOT_RESOURCE_OWNERSHIP",
        Title: "Resource ownership needs verification",
        Message: "Identify the owner of the underlying resource and track active operations separately from buffered data.",
        Impact: "Competing owners can consume the same input or close a resource still in use.",
        Severity: Severity.Attention,
        Stages: Stage.Runtime | Stage.PreReload);

    // 管理-04：对象池、依赖注入容器、序列化库和原生组件可能在模块外保存工厂、类型、借出对象或回调。
    // 核对实际组件版本和首次使用后的行为，确认能撤销登记、收回借用并在最后一次调用后解除引用。
    internal static readonly Rule ExternalRetention = new(
        Id: "AIX_HOT_EXTERNAL_RETENTION",
        Title: "External component may retain version-specific objects",
        Message: "Verify how the component releases cached types, outstanding leases, factories and callbacks.",
        Impact: "An external reference can keep retired code reachable after the module clears its own fields.",
        Severity: Severity.Attention,
        Stages: Stage.Runtime | Stage.PreReload);

    // 管理-04：已确认组件版本不支持本次必需的停止、注销或释放操作，直接换版会留下旧调用。
    // 改用支持这些操作的组件或集成方式，否则拒绝依赖此能力的换版。
    internal static readonly Rule UnsupportedComponent = new(
        Id: "AIX_HOT_UNSUPPORTED_COMPONENT",
        Title: "Component lacks required reload support",
        Message: "Use a component or integration that supports the required shutdown and cleanup operations.",
        Impact: "The external component can continue calling retired code or holding resources after the switch.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);
}
