// 各检查工具共用同一份规则定义，避免编号和诊断文字各写一遍。

namespace Aix.Hot;

public enum Severity
{
    // 已确定违反热更约束，禁止使用。
    Forbidden,

    // 需要进一步检查或特殊处理，不能仅凭写法判定无法热更。
    Attention
}

// 同一条规则在不同阶段能核实的条件不同，例如打包和装载前都要核对产物。
[Flags]
public enum Stage
{
    None = 0,
    Compile = 1 << 0,    // 编译源码
    Build = 1 << 1,      // 构建工程、核对发布产物
    Startup = 1 << 2,    // 节点启动时接纳程序集
    Runtime = 1 << 3,    // 平时跟踪工作和资源
    PreReload = 1 << 4,  // 换版前核对候选版本与当前环境
    Reload = 1 << 5,     // 暂停、迁移、提交或取消
    PostReload = 1 << 6  // 确认退役版本的清理和回收
}

// 代码热更约束规则
public readonly record struct Rule(
    // 规则编号，唯一
    string Id,
    // 规则名称
    string Title,
    // 命中时提示开发者如何处理
    string Message,
    // 这种写法对热更的具体影响
    string Impact,
    // 严重程度
    Severity Severity,
    // 要求检查的阶段，不代表对应检查已实现或执行过
    Stage Stages);
