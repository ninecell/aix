using Aix.Core;
using Aix.Service;

namespace SampleBoot;

// 提供 Agent 所需的计数服务，节点应在清单未列出它时自动补齐。
[ServiceDescriptor("sample.Counter")]
public sealed class Counter : Service
{
    public Counter()
    {
        BootOrder.Order.Add("sample.Counter");
    }
}
