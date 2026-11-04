using Aix.Hosting.Orchestration;

namespace Aix.Demo;

// demo 节点的编排器:Booter 装载完 Aix.Demo.dll 后找到它,调 Orchestrate() 拿启动清单。
// 启动顺序不在这里写:demo.Agent 的 [Service(Depends)] 声明依赖 demo.Counter,
// 框架展开闭包拓扑排序,Counter 自然排在 Agent 前面
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate() =>
        new Orchestration()
            // 组件桶:管理口(Aix.AdminConsole 是 Aix.Hosting 里的框架服务,捆绑在组件自己的 [Service(Depends)] 里)
            .Components(c => c.Add("Aix.AdminConsole"))
            // 服务桶:这个节点要起的服务;漏写的依赖(这里没漏)也会被闭包自动补上。
            // 按模式增减的写法:if (Node.Mode() == Modes.Dev) s.Add("demo.Gm");
            .Services(s => s.Add("demo.Agent", "demo.Counter"));
}
