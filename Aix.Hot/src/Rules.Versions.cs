// 单独看两份代码都可能合法。
// 对照来源版本、目标版本和实际依赖才能判断能否直接换版。

namespace Aix.Hot;

public static partial class Rules
{
    // 版本-01：来源版本不受支持、缺少中间转换步骤或目标与发布清单不符，可能把旧值按错误的版本解释。
    // 核对实际运行版本和目标内容，选择有完整转换依据的升级路径，不支持的跳版必须拒绝。
    internal static readonly Rule UnsupportedUpgrade = new(
        Id: "AIX_HOT_UNSUPPORTED_UPGRADE",
        Title: "Unsupported upgrade path",
        Message: "Verify the running and target versions and select a supported sequence of upgrades.",
        Impact: "Skipping a required conversion can make the upgraded node behave differently from a fresh deployment.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-01：可回收并不表示允许本次换版。漏掉必须重新绑定的上行依赖也会让部分调用继续使用旧实现。
    // 核对换版许可和所有受影响的引用者；只要范围不完整或包含不允许替换的模块，就不能提交。
    internal static readonly Rule InvalidReloadScope = new(
        Id: "AIX_HOT_INVALID_RELOAD_SCOPE",
        Title: "Invalid set of modules to reload",
        Message: "Include all required dependents and verify that each selected module can be replaced.",
        Impact: "An incomplete or disallowed replacement can leave incompatible versions running together.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-01：常量和省略的可选实参可能已经写进调用方，程序集引用表里甚至没有定义方。
    // 从构建依赖查找受影响的调用者，核实哪些需要重编，不能只重载原文件。
    internal static readonly Rule EmbeddedValue = new(
        Id: "AIX_HOT_EMBEDDED_VALUE",
        Title: "Value embedded in a caller",
        Message: "Check build dependencies and recompile callers that embed changed constants or optional arguments.",
        Impact: "A caller can keep using the old value even when the defining assembly has been replaced.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Build);

    // 版本-02：改名册不能改掉已绑定的类型，旧代码首次解析依赖时也可能误绑到新版。
    // 为两版分别确定依赖，验证已绑定和首次调用都指向预期版本，发现错绑就停止切换。
    internal static readonly Rule DependencyMismatch = new(
        Id: "AIX_HOT_DEPENDENCY_MISMATCH",
        Title: "Dependency resolved to the wrong version",
        Message: "Resolve each dependency against the intended version for both active and candidate modules.",
        Impact: "A call can execute old logic with new data or bind an active module to a rejected candidate.",
        Severity: Severity.Forbidden,
        Stages: Stage.Startup | Stage.PreReload | Stage.Reload);

    // 版本-03：集合元素、嵌套字段或状态容器里的实际类型变化后，父成员赋值成功也可能丢数据或强转失败。
    // 逐项核对必保成员和元素；缺少可用的迁移方式时报告具体路径，不能用空集合或默认值代替。
    internal static readonly Rule IncompatibleState = new(
        Id: "AIX_HOT_INCOMPATIBLE_STATE",
        Title: "Required state cannot be migrated",
        Message: "Provide a compatible mapping for every required member, nested value and collection element.",
        Impact: "A successful outer assignment can hide missing data or values of an obsolete type.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload | Stage.Reload);

    // 版本-03：递归类型的值可能为空、是一条链，也可能真正成环，不能仅凭类型声明认定无法迁移。
    // 检查实际引用关系和迁移能力；需要时先登记新对象再连接引用，无法恢复必保关系则拒绝。
    internal static readonly Rule RecursiveState = new(
        Id: "AIX_HOT_RECURSIVE_STATE",
        Title: "Recursive state needs a reference check",
        Message: "Distinguish null links, acyclic chains and cycles and verify that required links can be restored.",
        Impact: "Naive recursion can reject valid chains or repeatedly traverse the same object.",
        Severity: Severity.Attention,
        Stages: Stage.Compile | Stage.Reload);

    // 版本-03：存盘或传输的字节不随内存对象一起换版。字段顺序变化可能导致解码成功但值错位。
    // 分别验证旧数据读取和所需的双向通信，按稳定编号或明确的格式转换恢复含义。
    internal static readonly Rule SerializedData = new(
        Id: "AIX_HOT_SERIALIZED_DATA",
        Title: "Serialized format requires a compatibility check",
        Message: "Verify stored values and supported message directions against the old and new formats.",
        Impact: "A decoder can accept old bytes while assigning their values to the wrong fields.",
        Severity: Severity.Attention,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-04：队列中仍有旧请求或回信，新处理表却不能接收同名旧类型，发出过的工作就会失去结果。
    // 在切换前完成旧工作，提供兼容处理或转换，或明确告知调用方失败，不能让消息无声消失。
    internal static readonly Rule UnhandledMessage = new(
        Id: "AIX_HOT_UNHANDLED_MESSAGE",
        Title: "Pending message has no compatible handler",
        Message: "Drain, convert or explicitly reject affected requests and replies before switching handlers.",
        Impact: "A request can lose its reply or fail dispatch even when the new message has the same name.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 版本-05：新版需要的配置、依赖、实例数量或启动顺序可能变化，替换已有实例不会自动调整它们。
    // 对照运行中的编排结果，确认能补齐配置和依赖，不能在线调整时拒绝本次变化。
    internal static readonly Rule StartupChanges = new(
        Id: "AIX_HOT_STARTUP_CHANGES",
        Title: "Startup requirements have changed",
        Message: "Compare configuration, dependencies, instance counts and startup order with the running node.",
        Impact: "Replacing existing instances alone can leave new dependencies or configuration missing.",
        Severity: Severity.Attention,
        Stages: Stage.Build | Stage.PreReload);

    // 版本-05：只替换已启动实例，可能漏掉尚未使用的类型登记、反射查找和创建工厂，重启后又创建旧对象。
    // 提交前核对所有受影响的登记与工厂，验证首次创建和重启都能选到目标实现。
    internal static readonly Rule StaleFactory = new(
        Id: "AIX_HOT_STALE_FACTORY",
        Title: "Creation path still selects a retired implementation",
        Message: "Update affected registrations and factories, including those for instances not yet started.",
        Impact: "A later creation or restart can reintroduce retired code after a successful switch.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);
}
