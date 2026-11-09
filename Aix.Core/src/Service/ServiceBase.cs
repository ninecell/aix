using Aix.Conf;
using Aix.Core.Messaging;
using Aix.Core.Reloading;
using Aix.Core.Runtime;
using Aix.Logging;
using Microsoft.Extensions.Logging;

// ReSharper disable UnusedMember.Global

namespace Aix.Core.Service;

// ServiceBase 是所有 service 的基类
// 为了保证业务层写的各个 service 类在热更时能正常保留运行时数据
// 有2种做法:
// 1. 将所有业务数据放在 StateStore 中,框架会自动处理 state store 中的数据
// 2. 使用 StateField 字段,将需要保留的字段标记包, 由框架来处理(字段的顺序号不能变)

public abstract class ServiceBase
{
    protected string Kind { get; private set; } = null!;
    protected internal ILogger Log { get; private set; } = null!;
    protected Context Ctx { get; private set; } = null!;

    // Store 的 id 保持 0, 业务层可以从1开始
    [Reloadaware(Tips = "需要做数据迁移")]
    [StateField(Id = 0)]
    protected StateStore Store { get; set; } = new();

    // 获取本服务的配置对象(如果需要配置的话)
    protected bool GetConfig<T>(out T? config) where T : Section, new()
    {
        Meta.Get(Ctx.Kind, out var meta);
        if (meta.Conf == null)
        {
            config = null;
            return false;
        }

        Configure.TryGet<T>(out var cfg);
        config = cfg;
        return true;
    }

    protected internal void Setup(Context ctx)
    {
        Ctx = ctx;
        Kind = ctx.Kind;
        // logger 的名字决定怎么给这个服务调级别: [logging.level] 配置和 Logger.SetLevel 都是从名字开头起,
        // 按点号一段一段往短了匹配(配 Game.Room 就管得到 Game.Room.room-5)。
        Log = Logger.Create($"{ctx.Kind}.{ctx.Identity}");
    }

    // 服务自身初始化方法
    // 推荐在本方法中只做自身初始化相关的工作
    // 不调用其他服务的方法，避免其他服务还没有 ready
    // Init 方法被 aix 框架 严格 按依赖顺序逐个调用
    protected virtual Task<int> Init(InitArgs args)
    {
        return Task.FromResult(0);
    }


    // 服务二阶段启动方法
    // 在实际业务中，一个服务的启动过程可能比较复杂
    // 比如需要跨从多个服务获取数据，然后才能完成启动
    // Start 方法会被 aix 框架在 所有服务的 Init 完成之后 "并行" 调用
    // 在 start 方法中，可以调用其他服务
    protected virtual void Start(Request? request = null)
    {
    }

    // 服务自身停止方法
    // 推荐在本方法中实现服务停止前的准备工作，例如数据存盘，资源释放等
    // 本服务会被 aix 框架 严格 按照启动时的依赖顺序(倒序) 调用
    protected virtual Task<int> Stop(string? reason = null)
    {
        return Task.FromResult(0);
    }

    // 退出并结束本服务
    // 会被 aix 框架 并发 调用
    protected virtual void Exit()
    {
    }
}
