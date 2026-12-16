// 各检查工具共用同一份规则定义，避免编号和诊断文字各写一遍。

namespace Aix.Hot;

internal static class Rules
{
    internal static readonly Rule TaskRun = new(
        Id: "AIXLAB001",
        Title: "Direct Task.Run reference",
        Message: "Direct reference to System.Threading.Tasks.Task.Run",
        Category: "Experiment",
        EnabledByDefault: false);
}
