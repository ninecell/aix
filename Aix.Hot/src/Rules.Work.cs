// 列出换版时对后台任务、回调和资源的管理要求。
// 说明：可能跨版运行的工作需要核查，确认无人能接管或等待时才禁止交接。

namespace Aix.Hot;

public static partial class Rules
{
    // 管理-01：提醒核实调用方是否等待或管理 Task.Run 启动的任务。
    // 说明：直接调用或取得方法引用都不能证明任务无人管理，因此只提示核查。
    // 注意：调用者返回后，任务仍可能修改共享数据或阻止旧程序集卸载。
    // 说明：短期任务应等待完成；长期任务要明确由谁跟踪、停止并确认退出。
    internal static readonly Rule TaskRun = new(
        Id: "AIX_HOT_TASK_RUN",
        Title: "Direct Task.Run reference",
        Message: "Ensure the task is awaited or managed throughout its lifetime.",
        Impact: "An unfinished task may continue executing old code, modify shared state or prevent the old assembly from unloading.",
        Severity: Severity.Attention,
        Stages: Stage.Compile);

    // 管理-01：对可能在调用者返回后继续执行的工作，应明确启动者、所属版本和接管者。
    // 说明：不等待返回的任务、使用 async void、线程池回调或独立线程都可能让工作继续。已由 TaskRun 报告的位置不应重复提示。
    internal static readonly Rule DetachedWork = new(
        Id: "AIX_HOT_DETACHED_WORK",
        Title: "Work may outlive its caller",
        Message: "Await completion or register the creator, owning version and who will stop and observe the work.",
        Impact: "Returning from the caller does not guarantee that old code has stopped accessing state.",
        Severity: Severity.Attention,
        Stages: Stage.Compile);

    // 管理-01：禁止在旧工作可能跨版运行且无人等待或接管时交接。
    // 说明：调用方应等待工作完成，或将它交给能确认任务退出的模块，避免旧工作继续写入。
    internal static readonly Rule UnownedWork = new(
        Id: "AIX_HOT_UNOWNED_WORK",
        Title: "Untracked work can cross the reload boundary",
        Message: "Finish the work or assign an owner that can confirm completion before switching versions.",
        Impact: "Untracked work can write to retired state or keep the old assembly alive indefinitely.",
        Severity: Severity.Forbidden,
        Stages: Stage.Runtime | Stage.PreReload | Stage.Reload);

    // 管理-02：应跟踪每次回调登记，以便停用时准确撤销并等已开始的调用结束。
    // 注意：事件、定时器和工厂可能长期持有旧代码，即使是静态委托也一样。不能按名称误删新版登记。
    internal static readonly Rule CallbackRegistration = new(
        Id: "AIX_HOT_CALLBACK_REGISTRATION",
        Title: "Callback retained outside its owner",
        Message: "Track each registration, revoke that exact registration and wait for active callbacks to finish.",
        Impact: "An old callback can run after the switch or remain registered alongside its replacement.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Runtime);

    // 管理-03：应明确谁负责底层资源的读写和释放，分别跟踪进行中的操作和缓冲数据。
    // 注意：连接、文件、数据库会话和原生句柄的外层对象变了，底层资源可能还是同一个。
    internal static readonly Rule ResourceOwnership = new(
        Id: "AIX_HOT_RESOURCE_OWNERSHIP",
        Title: "Resource ownership needs verification",
        Message: "Identify the owner of the underlying resource and track active operations separately from buffered data.",
        Impact: "Competing owners can consume the same input or close a resource still in use.",
        Severity: Severity.Attention,
        Stages: Stage.Runtime | Stage.PreReload);

    // 管理-04：应核实外部组件能否释放缓存的类型、工厂、借出对象和回调。
    // 注意：对象池、依赖注入容器和序列化库等可能在首次使用后才持有引用。需按实际版本确认能否在最后一次调用后清理。
    internal static readonly Rule ExternalRetention = new(
        Id: "AIX_HOT_EXTERNAL_RETENTION",
        Title: "External component may retain version-specific objects",
        Message: "Verify how the component releases cached types, outstanding leases, factories and callbacks.",
        Impact: "An external reference can keep retired code reachable after the module clears its own fields.",
        Severity: Severity.Attention,
        Stages: Stage.Runtime | Stage.PreReload);

    // 管理-04：组件不支持必要的停止、注销或释放操作时，禁止依赖这些能力换版。
    // 说明：应更换组件或调整接入方式，防止切换后仍调用旧代码或占用资源。
    internal static readonly Rule UnsupportedComponent = new(
        Id: "AIX_HOT_UNSUPPORTED_COMPONENT",
        Title: "Component lacks required reload support",
        Message: "Use a component or integration that supports the required shutdown and cleanup operations.",
        Impact: "The external component can continue calling retired code or holding resources after the switch.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);
}
