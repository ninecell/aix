namespace Aix.Hosting.Orchestration;

// 一份编排 = 两桶清单,由编排器的 Orchestrate() 装出来:
//   组件 = 基础设施能力,一个名字代表一捆(rpc/tlog/ems/管理口),
//          捆绑关系写在组件自己代码的 [Service(Depends)] 里,清单只报名字
//   服务 = 这个节点跑的业务,条目可以带补充(端口参数、条目级依赖)
// 两桶底下同一条路:都是 kind,框架按 [Service(Depends)] 展开闭包、拓扑排序后逐个起
//
// 两个装桶方法都返回 this,链着写是一句,拆成两句各装各的也行:
//     new Orchestration()
//         .Components(c => c.Add("Aix.AdminConsole"))
//         .Services(s => s.Add("demo.Agent", "demo.Counter"));
// c/s 就是桶本身,使用者不必管它的类型:打点出来的是装/摘的动作,够用了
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

    // 服务桶:"demo.Agent"、"login.Gate".Args(7777) 这类条目
    public Orchestration Services(Action<ServiceList> fill)
    {
        fill(_services);
        return this;
    }

    // 框架读走两桶的口子,不进使用者的补全列表
    internal List<string> ComponentKinds => _components;

    internal ServiceList ServiceEntries => _services;
}
