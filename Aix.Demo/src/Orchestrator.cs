using Aix.Demo.Services;
using Aix.Hosting.Orchestration;

namespace Aix.Demo;

// demo 节点的编排器:Booter 装载完 Aix.Demo.dll 后找到它,调 Orchestrate() 拿启动清单。
// 启动顺序不在这里写:demo.Agent 的 [Service(Depends)] 声明依赖 demo.Counter,
// 框架展开闭包、按累计权重排序,Counter 被 Agent 依赖、累计更大,自然排在前面。
// 服务桶用 s.Add<Agent>() 类型直装(services.AddSingleton<T> 同款形状):
// 类改名/删类这里编译期就红;框架组件没有类型可引(Aix.AdminConsole 在 Aix.Hosting 里是 internal),退回裸串
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate()
    {
        return new Orchestration()
            // 组件桶:管理口(先报名字,组件怎么参与启动后面再讨论;
            // Aix.AdminConsole 在 Aix.Hosting 里是 internal,没有类型可引,只能报串)
            .Components(c => c.Add("Aix.AdminConsole"))
            // 服务桶:这个节点要起的服务;漏写的依赖(这里没漏)也会被闭包自动补上。
            // 按模式增减的写法:if (Node.Mode() == Modes.Dev) s.Add<Gm>();
            // 条目级补充的写法:s.Add<Activity>(depends: [Kind.Of<Alliance>()], weight: 1000000);
            .Services(s =>
            {
                s.Add<Agent>();
                s.Add<Counter>();
            });
    }
}
