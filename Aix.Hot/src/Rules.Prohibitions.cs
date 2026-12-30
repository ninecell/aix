// 列出必须拒绝使用构建产物或拒绝换版的情形。
// 注意：只有确认条件成立时才能报错，不能仅凭类型名判断。

namespace Aix.Hot;

public static partial class Rules
{
    // 禁止-01：禁止使用未完成必要检查的构建产物。
    // 注意：构建成功不代表所有交付文件都已检查。缺少记录、规则版本不符或检查异常时应重新检查。
    internal static readonly Rule MissingChecks = new(
        "AIX_HOT_MISSING_CHECKS",
        "Required checks are missing",
        "Run all required checks for the target and verify their results before accepting the build.",
        "Unchecked code can enter a release even when compilation succeeds.",
        Severity.Forbidden,
        Stage.Build | Stage.Startup | Stage.PreReload);

    // 禁止-01：文件内容变化后，禁止沿用原检查结果。
    // 说明：使用前应确认文件内容与通过检查时一致。若文件指纹不匹配，必须重新检查。
    internal static readonly Rule ArtifactMismatch = new(
        "AIX_HOT_ARTIFACT_MISMATCH",
        "Artifact differs from the checked build",
        "Use the exact artifact that passed the checks or validate the replacement.",
        "The recorded checks do not cover the code that would run.",
        Severity.Forbidden,
        Stage.Build | Stage.Startup | Stage.PreReload);

    // 禁止-02：实例自身的类型、基类、接口或泛型类型实参依赖即将卸载的类型时，禁止保留该实例。
    // 注意：清空字段无法解除类型依赖，需重建实例或移除依赖。临时调用泛型方法不在此限。
    internal static readonly Rule RetainedTypeDependency = new(
        "AIX_HOT_RETAINED_TYPE_DEPENDENCY",
        "Retained instance bound to a retiring type",
        "Recreate the instance or remove the retiring type from its type hierarchy and generic arguments.",
        "The live instance keeps the old type loaded even after its fields are cleared.",
        Severity.Forbidden,
        Stage.PreReload | Stage.Reload);

    // 禁止-03：禁止在准备新版时改写旧版仍需使用的数据。
    // 注意：构造、属性赋值和自定义转换也可能改写原值。应在副本上计算，或等新版接手后再写。
    internal static readonly Rule SharedStateWrite = new(
        "AIX_HOT_SHARED_STATE_WRITE",
        "Shared state modified during preparation",
        "Prepare changes on a separate copy or defer writes until the new version takes ownership.",
        "Discarding the candidate leaves the active version with modified state.",
        Severity.Forbidden,
        Stage.Compile | Stage.Reload);

    // 禁止-03：禁止候选版在提交前执行不可撤销的操作。
    // 注意：模块初始化器和静态构造也不能提前接收正式请求、写库或发奖，取消换版无法撤销这些结果。
    internal static readonly Rule PrematureSideEffect = new(
        "AIX_HOT_PREMATURE_SIDE_EFFECT",
        "Irreversible action before commit",
        "Keep the candidate isolated and defer irreversible actions until commit.",
        "External changes can survive a cancelled reload and be applied twice by the active version.",
        Severity.Forbidden,
        Stage.Compile | Stage.PreReload | Stage.Reload);

    // 禁止-04：如果模块直接依赖即将卸载的实现，就不能原样保留该模块。
    // 说明：应解除依赖或将引用者一起换版。状态与逻辑是否分项目不是判断依据。
    internal static readonly Rule ConflictingDependency = new(
        "AIX_HOT_CONFLICTING_DEPENDENCY",
        "Retained module depends on a retiring implementation",
        "Remove the dependency or include the dependent module in the reload.",
        "Keeping the dependent module can preserve old bindings and prevent the old implementation from unloading.",
        Severity.Forbidden,
        Stage.Build | Stage.PreReload);
}
