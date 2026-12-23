namespace Aix.Hosting.Orchestration;

// 业务工程里的编排器:一个节点进程装进来的业务程序集里,必须有且只有一个实现本接口的类。
// Booter 装载完程序集后找到它、调 Orchestrate() 拿到启动清单。
// 它住在业务工程里,随业务一起热更:换版后跑的清单就是新版本自己的
public interface IOrchestrator
{
    // 编排本节点的启动清单:哪些服务、要装载哪些配置文件。
    // 框架只在启动线程调这一次,拿到返回值立刻把清单读走,实例与类型即弃。
    // 模式判断用 Node.Mode();按条件改配置用 Config.Space("main").Set(key, value)。
    // 交出来的清单会被框架长期持有,只能放 kind 字符串和基本类型的 args——
    // 一旦碰业务类型,旧程序集就被钉死在内存里,热更每换一版漏一版(见 ServiceEntry 的注)
    Orchestration Orchestrate();
}
