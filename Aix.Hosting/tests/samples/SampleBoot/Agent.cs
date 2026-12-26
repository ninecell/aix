using Aix.Core;
using Aix.Service;

namespace SampleBoot;

// 只在编排中列出 Agent 时，节点也应先启动它依赖的 Counter。
[ServiceDescriptor("sample.Agent", Depends = ["sample.Counter"])]
public sealed class Agent : Service
{
    public Agent()
    {
        BootOrder.Order.Add("sample.Agent");
    }
}
