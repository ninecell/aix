// 这些行为会破坏换版的前提。只有确认条件成立时才能报错，不能仅凭类型名判断。

namespace Aix.Hot;

public static partial class Rules
{
    // 禁止-01：构建成功不代表必要检查已执行，漏检的工程或外带的程序集可能把违规代码带上线。
    // 对照交付范围逐项核实检查已完成，缺少记录、规则版本不符或检查异常时重新检查。
    internal static readonly Rule MissingChecks = new(
        Id: "AIX_HOT_MISSING_CHECKS",
        Title: "Required checks are missing",
        Message: "Run all required checks for the target and verify their results before accepting the build.",
        Impact: "Unchecked code can enter a release even when compilation succeeds.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.Startup | Stage.PreReload);

    // 禁止-01：检查后又替换了文件，原来的检查结果无法说明新文件是否符合约束。
    // 接纳前比对实际文件与受检产物的内容指纹，不一致就拒绝这份产物。
    internal static readonly Rule ArtifactMismatch = new(
        Id: "AIX_HOT_ARTIFACT_MISMATCH",
        Title: "Artifact differs from the checked build",
        Message: "Use the exact artifact that passed the checks or validate the replacement.",
        Impact: "The recorded checks do not cover the code that would run.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.Startup | Stage.PreReload);

    // 禁止-02：要保留的实例若通过自身类型、基类、接口或泛型参数绑定了退役类型，清空字段也无法卸载旧版。
    // 连同外层实例一起重建，或让它只依赖本次保持不变的类型。临时泛型方法调用不属于这种情况。
    internal static readonly Rule RetainedTypeDependency = new(
        Id: "AIX_HOT_RETAINED_TYPE_DEPENDENCY",
        Title: "Retained instance bound to a retiring type",
        Message: "Recreate the instance or remove the retiring type from its type hierarchy and generic arguments.",
        Impact: "The live instance keeps the old type loaded even after its fields are cleared.",
        Severity: Severity.Forbidden,
        Stages: Stage.PreReload | Stage.Reload);

    // 禁止-03：准备阶段若写入旧版还要使用的数据，丢弃候选实例也恢复不了原值。
    // 检查构造、属性赋值和自定义转换中的写入；在独立副本上计算，或等正式接手后再写。
    internal static readonly Rule SharedStateWrite = new(
        Id: "AIX_HOT_SHARED_STATE_WRITE",
        Title: "Shared state modified during preparation",
        Message: "Prepare changes on a separate copy or defer writes until the new version takes ownership.",
        Impact: "Discarding the candidate leaves the active version with modified state.",
        Severity: Severity.Forbidden,
        Stages: Stage.Compile | Stage.Reload);

    // 禁止-03：候选版若在可取消阶段正式接单、写库或发奖，取消换版不能撤销已经生效的结果。
    // 模块初始化器和静态构造也要遵守这个限制；把不可撤销的操作推迟到提交后。
    internal static readonly Rule PrematureSideEffect = new(
        Id: "AIX_HOT_PREMATURE_SIDE_EFFECT",
        Title: "Irreversible action before commit",
        Message: "Keep the candidate isolated and defer irreversible actions until commit.",
        Impact: "External changes can survive a cancelled reload and be applied twice by the active version.",
        Severity: Severity.Forbidden,
        Stages: Stage.Compile | Stage.PreReload | Stage.Reload);

    // 禁止-04：声明本次独立保留的模块却直接依赖必须退役的实现，会继续调用旧代码。
    // 解除这条依赖或把引用者纳入换版范围。状态与逻辑是否分项目不是判断依据。
    internal static readonly Rule ConflictingDependency = new(
        Id: "AIX_HOT_CONFLICTING_DEPENDENCY",
        Title: "Retained module depends on a retiring implementation",
        Message: "Remove the dependency or include the dependent module in the reload.",
        Impact: "Keeping the dependent module can preserve old bindings and prevent the old implementation from unloading.",
        Severity: Severity.Forbidden,
        Stages: Stage.Build | Stage.PreReload);
}
