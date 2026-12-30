// 列出新旧版本之间的兼容性要求。
// 说明：判断能否换版还要对照实际依赖，不能只看两版代码各自是否合法。

namespace Aix.Hot;

public static partial class Rules
{
    // 版本-01：只允许沿受支持且转换步骤完整的路径升级。
    // 注意：需核对实际运行版本和发布清单中的目标内容。跳过必要的转换可能让新版误读旧值。
    internal static readonly Rule UnsupportedUpgrade = new(
        Id: "AIX_HOT_UNSUPPORTED_UPGRADE",
        Title: "Unsupported upgrade path",
        Message: "Verify the running and target versions and select a supported sequence of upgrades.",
        Impact: "Skipping a required conversion can make the upgraded node behave differently from a fresh deployment.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-01：换版范围必须涵盖所有需要重新绑定的模块，且每个模块都允许替换。
    // 注意：可回收不代表允许本次换版。漏掉受影响的引用者会让部分调用继续使用旧实现。
    internal static readonly Rule InvalidReloadScope = new(
        Id: "AIX_HOT_INVALID_RELOAD_SCOPE",
        Title: "Invalid set of modules to reload",
        Message: "Include all required dependents and verify that each selected module can be replaced.",
        Impact: "An incomplete or disallowed replacement can leave incompatible versions running together.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-01：常量或可选参数的默认值变化时，应核实哪些调用方需要重新编译。
    // 注意：编译器可能把旧值直接写入调用代码，不留下对定义该值的程序集的引用。应从构建依赖查找受影响的项目。
    internal static readonly Rule EmbeddedValue = new(
        Id: "AIX_HOT_EMBEDDED_VALUE",
        Title: "Value embedded in a caller",
        Message: "Check build dependencies and recompile callers that embed changed constants or optional arguments.",
        Impact: "A caller can keep using the old value even when the defining assembly has been replaced.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Build);

    // 版本-02：新旧两版的依赖都必须指向各自预期的版本。
    // 注意：修改登记表不会改变已绑定的类型，还要防止旧代码首次解析依赖时误用新版。
    internal static readonly Rule DependencyMismatch = new(
        Id: "AIX_HOT_DEPENDENCY_MISMATCH",
        Title: "Dependency resolved to the wrong version",
        Message: "Resolve each dependency against the intended version for both active and candidate modules.",
        Impact: "A call can execute old logic with new data or bind an active module to a rejected candidate.",
        Severity: Severity.Forbidden,
        Stages: Stage.Startup | Stage.PreReload | Stage.Reload);

    // 版本-03：必须保留的状态无法完整迁移时，禁止用默认值或空集合代替。
    // 注意：外层赋值成功不代表嵌套字段和集合元素都能使用。应逐项核对并报告无法迁移的具体路径。
    internal static readonly Rule IncompatibleState = new(
        Id: "AIX_HOT_INCOMPATIBLE_STATE",
        Title: "Required state cannot be migrated",
        Message: "Provide a compatible mapping for every required member, nested value and collection element.",
        Impact: "A successful outer assignment can hide missing data or values of an obsolete type.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload | Stage.Reload);

    // 版本-03：迁移递归结构前应核实实际引用关系能否恢复。
    // 说明：递归类型的值可能为空、成链或成环。必要时先登记新对象再连接引用，无法恢复必要关系时应拒绝迁移。
    internal static readonly Rule RecursiveState = new(
        Id: "AIX_HOT_RECURSIVE_STATE",
        Title: "Recursive state needs a reference check",
        Message: "Distinguish null links, acyclic chains and cycles and verify that required links can be restored.",
        Impact: "Naive recursion can reject valid chains or repeatedly traverse the same object.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Reload);

    // 版本-03：应验证新版能否正确读取旧存档，以及新旧版本能否按要求互发消息。
    // 注意：字段顺序变化可能让解码成功但值错位。应按稳定编号或明确的格式转换恢复原意。
    internal static readonly Rule SerializedData = new(
        Id: "AIX_HOT_SERIALIZED_DATA",
        Title: "Serialized format requires a compatibility check",
        Message: "Verify stored values and supported message directions against the old and new formats.",
        Impact: "A decoder can accept old bytes while assigning their values to the wrong fields.",
        Severity: Severity.Attention,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-04：切换处理程序前必须安排好待处理的旧请求和回信。
    // 注意：同名的新旧消息类型未必兼容。应处理完旧消息、提供兼容处理或转换，或明确告知调用方失败。
    internal static readonly Rule UnhandledMessage = new(
        Id: "AIX_HOT_UNHANDLED_MESSAGE",
        Title: "Pending message has no compatible handler",
        Message: "Drain, convert or explicitly reject affected requests and replies before switching handlers.",
        Impact: "A request can lose its reply or fail dispatch even when the new message has the same name.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 版本-05：换版前应核对新版所需的配置、依赖、实例数量和启动顺序。
    // 注意：替换现有实例不会自动补齐这些条件，无法在线调整时应拒绝本次变化。
    internal static readonly Rule StartupChanges = new(
        Id: "AIX_HOT_STARTUP_CHANGES",
        Title: "Startup requirements have changed",
        Message: "Compare configuration, dependencies, instance counts and startup order with the running node.",
        Impact: "Replacing existing instances alone can leave new dependencies or configuration missing.",
        Severity: Severity.Attention,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-05：提交前必须确保首次创建和重启实例时都能选到目标实现。
    // 注意：只替换正在运行的实例会漏掉尚未使用的类型登记、反射查找和创建工厂。
    internal static readonly Rule StaleFactory = new(
        Id: "AIX_HOT_STALE_FACTORY",
        Title: "Creation path still selects a retired implementation",
        Message: "Update affected registrations and factories, including those for instances not yet started.",
        Impact: "A later creation or restart can reintroduce retired code after a successful switch.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);
}
