// 各检查工具共用同一份规则定义，避免编号和诊断文字各写一遍。

namespace Aix.Hot;

public enum Severity
{
    // 已确定违反热更约束，禁止使用。
    Forbidden,

    // 需要进一步检查或特殊处理，不能仅凭写法判定无法热更。
    Attention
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
    Severity Severity);

public static class Rules
{
    // Task.Run 启动的任务可能在调用者返回后继续运行。
    // 换版时若任务还没结束，旧代码可能继续修改共享数据，也可能阻止旧程序集卸载。
    // 短期任务应等待完成；长期任务要明确由谁跟踪、停止并确认退出。
    // 仅凭 Task.Run 调用无法判断任务是否已受管理，因此只提示检查。
    internal static readonly Rule TaskRun = new(
        Id: "AIX_HOT_TASK_RUN",
        Title: "Direct Task.Run reference",
        Message: "Ensure the task is awaited or managed throughout its lifetime.",
        Impact: "An unfinished task may continue executing old code, modify shared state or prevent the old assembly from unloading.",
        Severity: Severity.Attention);
}
