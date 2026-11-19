using Aix.Core.Service;

namespace SampleBoot;

// 登记不等于起:它有 [Service]、会被 Discover 扫进登记表,
// 但没人报它、没人依赖它,也不被依赖补全拉进,启动清单里就没有它
[Service("sample.Hub")]
public sealed class Hub : ServiceBase
{
    public Hub()
    {
        BootOrder.Order.Add("sample.Hub");
    }
}
