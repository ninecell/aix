using Aix.Core;
using Aix.Service;

namespace SampleBoot;

// 模拟依赖 Counter 的服务，用于验证只列出 Agent 时也会先启动 Counter。
[ServiceDescriptor("sample.Agent", Depends = ["sample.Counter"])]
public sealed class Agent : Service
{
    public Agent()
    {
        BootOrder.Order.Add("sample.Agent");
    }
}
