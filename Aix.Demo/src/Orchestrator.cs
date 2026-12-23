using Aix.Demo.Services;
using Aix.Hosting.Orchestration;

namespace Aix.Demo;

// demo 节点的编排器:Booter 装载完 Aix.Demo.dll 后找到它,调 Orchestrate() 拿启动清单。
// 启动顺序不在这里写:demo.Agent 的 [ServiceDescriptor(Depends)] 声明依赖 demo.Counter,
// 框架展开依赖、按累计权重排序,Counter 被 Agent 依赖、累计更大,自然排在前面。
// 服务桶用 s.Add<Agent>() 类型直装(services.AddSingleton<T> 同款形状):
// 类改名/删类这里编译期就红
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate()
    {
        return new Orchestration()
            // 配置桶:要额外装载的配置文件,按书写顺序装、后装的盖先装的(装载归 Booter)。
            // conf/agent.toml 是 Agent 的 [agent] 配置段, 少装它 Booter 过不了 Conf 槽校验
            .Config(c => c.Include("conf/agent.toml"))
            .Config(c => c.Include("conf/badstop.toml"))
            // 服务桶:这个节点要起的服务;漏写的依赖(这里没漏)也会被自动补进清单。
            // 按模式增减的写法:if (Node.Mode() == Modes.Dev) s.Add<Gm>();
            // 条目级补充的写法:s.Add<Activity>(depends: [Kind.Of<Alliance>()], weight: 1000000);
            .Services(s =>
            {
                s.Add<Agent>();
                s.Add<Counter>();
                // 大种子权重 = 最先起、最后停(启动按累计权重从大到小)。
                // BadStop 是停服异常观察件, 放在停止序末尾: 它失败时前面的服务都已退场,
                // 重试轮走 Reference.Exists 跳过分支, 断点续停全程在日志里可见
                s.Add<BadStop>(weight: 1_000_000);
            });
    }
}
