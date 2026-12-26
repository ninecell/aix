namespace Aix.Hosting.Orchestration;

// 为节点指定要启动的服务和要加载的配置文件。
// 注意：节点选中的程序集必须恰好包含一个具体实现，且该类型必须是封闭类型并有公共无参构造函数。
public interface IOrchestrator
{
    // 生成当前节点的启动清单。
    // 说明：节点启动时调用一次。可通过 Node.Mode() 判断启动模式，用 Config.Space("main").Set(key, value) 修改配置。
    // 注意：启动清单只记录服务名称和配置数据，不保留业务类型或实例，以免阻止旧程序集卸载。
    Orchestration Orchestrate();
}
