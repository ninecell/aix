using Aix.Core;
using Aix.Service;

namespace SampleBoot;

[ServiceDescriptor("sample.Counter")]
public sealed class Counter : Service
{
    public Counter()
    {
        BootOrder.Order.Add("sample.Counter");
    }
}
