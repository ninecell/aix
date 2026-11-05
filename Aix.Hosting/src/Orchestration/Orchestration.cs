namespace Aix.Hosting.Orchestration;

// 一份编排 = 两桶清单,由编排器的 Orchestrate() 装出来:
//   组件 = 基础设施能力,一个名字代表一捆(rpc/tlog/ems/管理口),清单只报名字
//   服务 = 这个节点跑的业务,条目可以带补充(条目级依赖/权重)
// 服务桶按 [Service(Depends)] 展开闭包、按累计权重排出启动顺序后逐个起;
// 组件桶先只收集,怎么参与启动,后面再讨论
//
// 两个装桶方法都返回 this,链着写是一句,拆成两句各装各的也行:
//     new Orchestration()
//         .Components(c => c.Add("Aix.AdminConsole"))
//         .Services(s => s.Add<Agent>());
// c/s 就是桶本身,使用者不必管它的类型:打点出来的是装/摘的动作,够用了。
// 条件增减写 if(Node.Mode() == Modes.Dev) s.Add<Gm>();
// 条目级补充用具名参数:s.Add<Activity>(depends: [Kind.Of<Alliance>()], weight: 1000000)
public sealed class Orchestration
{
    private readonly List<string> _components = [];
    private readonly ServiceList _services = new();

    // 组件桶:只报名字,不带参数
    public Orchestration Components(Action<List<string>> fill)
    {
        fill(_components);
        return this;
    }

    // 服务桶:"demo.Agent" 这类条目
    public Orchestration Services(Action<ServiceList> fill)
    {
        fill(_services);
        return this;
    }

    // 框架读桶的口子,不进使用者的补全列表(组件桶暂无人读,后面再讨论)
    internal List<string> ComponentKinds => _components;

    internal ServiceList ServiceEntries => _services;
}
