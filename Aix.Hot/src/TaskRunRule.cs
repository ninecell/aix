// 集中定义 Task.Run 实验规则的编号和描述，让检查工具共用同一份文字。
// 只用常量，编译器加载分析器时不需要再加载 Aix.Hot。

namespace Aix.Hot;

internal static class TaskRunRule
{
    internal const string Id = "AIXLAB001";
    internal const string Title = "Direct Task.Run reference";
    internal const string Message = "Direct reference to System.Threading.Tasks.Task.Run";
    internal const string Category = "Experiment";
    internal const bool EnabledByDefault = false;
}
