using Aix.Demo.Services;
using Aix.Hosting.Orchestration;

namespace Aix.Demo;

// 指定演示节点要加载的配置文件和要启动的服务。
public static class Orchestrator
{
    // 为 demo 节点列出附加配置文件和要启动的三个服务。
    [Orchestrator("demo")]
    public static void Demo(Orchestration o)
    {
        // Agent 和 BadStop 声明了必需的配置段，缺少对应配置时服务无法启动。
        o.Config(c => c.Include("conf/agent.toml"));
        o.Config(c => c.Include("conf/badstop.toml"));

        o.Services(s =>
        {
            // Agent 依赖 Counter，因此即使先列出 Agent，Counter 也会先启动。
            s.Add<Agent>();
            s.Add<Counter>();
            // 让 BadStop 最先启动、最后停止，这样重试停服时就能观察到已退出的服务被跳过。
            s.Add<BadStop>(weight: 1_000_000);
        });
    }
}
