using Aix.Core.Messaging;
using Aix.Core.Service;

namespace Aix.Core.Runtime;

// program hot reload

public partial class Runtime
{
    // 1. 如果 C# 中有一些外部数据,比如 C++ 寻路库中导出的导航图数据
    //    在 C# 中应该怎么标记这些数据不需要热更?
    // 2. 对于一些外部库,比如 C++ 的库, assembly 要怎么处理
    // 3. 能否精细化控制,比如没改动的,就不变
    internal Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // 0. 检查是否可热更? 比如记录了状态数据的类, 字段是否健康?
        // 1. 将 service 实例中的 state store 序列化(抹去就的类型信息)
        // 2. 使用 assembly 中新的 service class, 创建新的 service 实例
        // 3. 将新的 service 实例赋值给 runtime
        // 4. 记录日志

        Meta.Get(Kind, out var meta);
        _service = (ServiceBase)Activator.CreateInstance(meta.Class)!;

        foreach (var t in assembly.GetTypes())
            // if (t.GetCustomAttribute<ServiceAttribute>(false) is null) continue;
            Meta.Replace(Meta.Resolve(t));

        throw new NotImplementedException();
    }
}
