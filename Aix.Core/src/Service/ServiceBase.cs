using Aix.Core.Reloading;
using Microsoft.Extensions.Logging;
using Proto;

namespace Aix.Core.Service;

// ServiceBase 是所有 service 的基类
// 为了保证业务层写的各个 service 类在热更时能正常保留运行时数据
// 有2种做法:
// 1. 将所有业务数据放在 StateStore 中,框架会自动处理 state store 中的数据
// 2. 使用 StateField 字段,将需要保留的字段标记包, 由框架来处理(字段的顺序号不能变)

public abstract class ServiceBase
{
    protected internal IContext ActorContext { get; internal set; } = null!;
    protected internal ILogger Logger { get; internal set; } = null!;

    // Store 的 id 保持 0, 业务层可以从1开始
    [Reloadaware(Tips = "需要做数据迁移")]
    [StateField(Id = 0)]
    protected internal StateStore Store { get; internal set; } = new();
}
