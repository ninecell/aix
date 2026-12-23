using Aix.Core;
using Aix.Service;

namespace SampleBoot;

// 依赖 sample.Counter:被 Agent 依赖、累计更大,Counter 先起(创建顺序记进 BootOrder,端到端测试断言它)
[ServiceDescriptor("sample.Agent", Depends = ["sample.Counter"])]
public sealed class Agent : Service
{
    public Agent()
    {
        BootOrder.Order.Add("sample.Agent");
    }
}
