namespace Aix.Hosting.Orchestration;

// 一份编排 = 两份清单,由编排器的 Orchestrate() 装出来:
//   服务 = 这个节点跑的业务,条目可以带补充(条目级依赖/权重)
//   配置 = 要额外装载的配置文件清单(只记账不装载:装载是 Booter 的事,
//          按书写顺序逐个装,后装的盖先装的)
// 没有组件桶:组件不进框架词表,它是作者模式——锚服务 + 点前缀 kind + 静态门面,
// 报名走服务桶(s.Add),配置走配置桶(c.Include)
//
// 两个装桶方法都返回 this,链着写是一句,拆成两句各装各的也行:
//     new Orchestration()
//         .Conf(c => c.Include("conf/db.toml"))
//         .Services(s => s.Add<Agent>());
// c/s 就是桶本身,使用者不必管它的类型:打点出来的是装的动作,够用了。
// 条件装载写 if (Node.Mode() == Modes.Run) c.Include("conf/db_prod.toml");
// 条件增减写 if(Node.Mode() == Modes.Dev) s.Add<Gm>();
// 条目级补充用具名参数:s.Add<Activity>(depends: [Kind.Of<Alliance>()], weight: 1000000)
public sealed class Orchestration
{
    private readonly ConfList _conf = new();
    private readonly ServiceList _services = new();

    // 配置桶:记要额外装载的配置文件(只记账,装载归 Booter)
    public Orchestration Conf(Action<ConfList> fill)
    {
        fill(_conf);
        return this;
    }

    // 服务桶:"demo.Agent" 这类条目
    public Orchestration Services(Action<ServiceList> fill)
    {
        fill(_services);
        return this;
    }

    // 框架读桶的口子,不进使用者的补全列表
    internal IReadOnlyList<string> ConfigFiles => _conf.Files;

    internal ServiceList ServiceEntries => _services;
}
