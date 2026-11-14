using Aix.Core.Service;

namespace SampleBoot;

[Service("sample.Counter")]
public sealed class Counter : ServiceBase
{
    public Counter()
    {
        BootOrder.Order.Add("sample.Counter");
    }
}
