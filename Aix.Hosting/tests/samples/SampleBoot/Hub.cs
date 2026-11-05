using Aix.Core.Service;

namespace SampleBoot;

// 组件桶样例:组件桶里只报名字;组件怎么参与启动,后面再讨论
[Service(Kind = "sample.Hub")]
public sealed class Hub : ServiceBase
{
    public Hub()
    {
        BootOrder.Order.Add("sample.Hub");
    }
}
