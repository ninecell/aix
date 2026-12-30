namespace Aix.Hosting.Orchestration;

// 汇总节点要额外加载的配置文件和要启动的服务。
// 说明：框架创建清单并传给编排方法，可以分开填写，也可以连续调用。
//     [Orchestrator("game")]
//     public static void Game(Orchestration o) =>
//         o.Config(c => c.Include("conf/db.toml")).Services(s => s.Add<Agent>());
public sealed class Orchestration
{
    private readonly ConfList _conf = new();

    // 向配置文件清单添加条目，并返回当前编排对象。
    // 说明：这里只记录路径。编排方法返回后才按添加顺序加载文件，方法内还读不到新增配置。
    public Orchestration Config(Action<ConfList> fill)
    {
        fill(_conf);
        return this;
    }

    // 编辑服务清单，并返回当前编排对象。
    public Orchestration Services(Action<ServiceList> fill)
    {
        fill(ServiceEntries);
        return this;
    }

    // 按加载顺序排列的附加配置文件路径。
    internal IReadOnlyList<string> ConfigFiles => _conf.Files;

    // 编排器指定的服务清单，尚未补齐依赖或排序。
    internal ServiceList ServiceEntries { get; } = new();
}
