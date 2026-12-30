using Aix.Core;
using Aix.Service;

namespace SampleBoot;

// 作为 Agent 依赖的单例，验证节点能否自动补齐启动清单中未列出的服务。
[ServiceDescriptor("sample.Counter")]
public sealed class Counter : Service
{
    public Counter()
    {
        BootOrder.Order.Add("sample.Counter");
    }
}
