using Aix.Core.Service;

namespace SampleBoot;

// 依赖 sample.Counter:拓扑排序让 Counter 先起(创建顺序记进 BootOrder,端到端测试断言它)
[Service(Kind = "sample.Agent", Depends = ["sample.Counter"])]
public sealed class Agent : ServiceBase
{
    public Agent()
    {
        BootOrder.Order.Add("sample.Agent");
    }
}
