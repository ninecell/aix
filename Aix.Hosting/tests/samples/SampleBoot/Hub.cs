using Aix.Core.Service;

namespace SampleBoot;

// 组件桶样例:组件也是服务,清单里只报名字
// (真组件是一个名字代表一捆,捆绑写在它自己的 [Service(Depends)] 里;这里没有依赖,取最简)
[Service(Kind = "sample.Hub")]
public sealed class Hub : ServiceBase
{
    public Hub()
    {
        BootOrder.Order.Add("sample.Hub");
    }
}
