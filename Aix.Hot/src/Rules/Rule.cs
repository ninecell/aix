// 描述一条热更规则，不依赖具体检查工具的诊断类型。

namespace Aix.Hot;

internal readonly record struct Rule(
    string Id,
    string Title,
    string Message,
    string Category,
    bool EnabledByDefault);
