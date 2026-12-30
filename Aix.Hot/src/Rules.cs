// 定义各检查工具共用的热更规则，统一规则编号和诊断文字。
// 说明：注释中的“管理-01”等编号对应《热更实施计划与规则清单》中的分组，每条规则的诊断编号由 Id 指定。

namespace Aix.Hot;

// 标明热更规则的严重程度，区分明确禁止和需要核实的情况。
public enum Severity
{
    // 已确定违反热更约束，禁止使用。
    Forbidden,

    // 需要进一步检查或特殊处理，不能仅凭写法判定无法热更。
    Attention
}

// 指定规则要求在哪些阶段检查，可组合多个阶段。
// 注意：指定阶段不代表相应检查已经实现或执行。
[Flags]
public enum Stage
{
    None = 0,
    Compile = 1 << 0,    // 编译源码
    Build = 1 << 1,      // 构建工程、核对发布产物
    Startup = 1 << 2,    // 节点启动时检查待加载的程序集
    Runtime = 1 << 3,    // 运行期间跟踪任务和资源
    PreReload = 1 << 4,  // 换版前核对候选版本与当前环境
    Reload = 1 << 5,     // 暂停、迁移、提交或取消
    PostReload = 1 << 6  // 确认旧版或已取消的候选版是否已回收
}

// 描述一条热更约束、违反它的后果和处理建议。
public readonly record struct Rule(
    // 唯一标识规则，也用作诊断编号。
    string Id,
    // 概括规则内容的诊断标题。
    string Title,
    // 命中规则时给出的处理建议。
    string Message,
    // 违反约束可能对热更造成的影响。
    string Impact,
    // 区分必须禁止的行为和需要进一步核实的情况。
    Severity Severity,
    // 规则要求检查的阶段。
    Stage Stages);
