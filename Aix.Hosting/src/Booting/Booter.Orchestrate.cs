using System.Reflection;
using Aix.Core;
using Aix.Core.Service;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Booting;

internal partial class Booter
{
    // 根据节点的启动编排文件，生成待启动的服务列表（根据依赖进行权重排序）
    private List<ServiceEntry> StartOrchestration(IReadOnlyList<Assembly> assemblies)
    {
        // find orchestration module
        var orchestrator = OrchestratorFinder.Find(assemblies.SelectMany(OrchestratorFinder.Types));
        var orchestration = orchestrator.Orchestrate();
        if (orchestration is null)
            throw new Exception($"no orchestration found for node {NodeName}");

        // 读取 编排模块 中额外指定的配置
        foreach (var file in orchestration.ConfigFiles)
            Configure.Load(Basedir, file);

        // 根据 编排模块 中的 service 列表生成待启动服务列表
        // 对 编排模块 中的服务列表及依赖关系进行排序
        List<ServiceEntry> entries = [.. orchestration.ServiceEntries.Entries];
        var metas = DiscoverServices(assemblies);
        var orderedServices = StartupOrder.Expand(entries, metas);
        return orderedServices;
    }

    // 起服务前的三步:扫 [Service] 登记 → 找编排器拿清单 → 展开依赖、算累计权重排启动顺序
    private static IReadOnlyDictionary<string, Meta> DiscoverServices(IReadOnlyList<Assembly> assemblies)
    {
        // assemblies 是装载出来的全部程序集(libs + apps,libs 里的组件锚服务也要登记)
        // 所以还得把 aix 框架的程序集一起交给 Discover 扫描登记(只是扫描登记, 不是加载: 它早就在内存里了)
        // var thisAssembly = Assembly.GetExecutingAssembly();
        List<Assembly> composed = [.. assemblies /*, thisAssembly*/];
        var metas = Services.Discover(composed);
        foreach (var meta in metas.Values) Meta.Add(meta);

        // 同类重复登记时原声明仍生效。编排只看本次扫描到的服务，不能把其它已登记的服务也带进来。
        var registered = Meta.Metas;
        return metas.Keys.ToDictionary(kind => kind, kind => registered[kind]);
    }
}
