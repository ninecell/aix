using Aix.Core.Messaging;
using Aix.Core.Service;

namespace Aix.Core.Runtime;

public partial class Runtime
{
    private Task<ReloadResponse> Reload(ReloadRequest request)
    {
        // 0. 检查是否可热更? 比如记录了状态数据的类, 字段是否健康?
        // 1. 将 service 实例中的 state store 序列化(抹去就的类型信息)
        // 2. 使用 assembly 中新的 service class, 创建新的 service 实例
        // 3. 将新的 service 实例赋值给 runtime
        // 4. 记录日志
        var files = request.Files;
        if (files.Count == 0)
        {
            _context.Info("reloader: no files to reload");
            return Task.FromResult(new ReloadResponse(true));
        }

        Meta.Get(Kind, out var meta);
        _service = (ServiceBase)Activator.CreateInstance(meta.Class)!;
        _service.Setup(_context);
        // TODO: service 状态数据迁移

        // foreach (var t in assembly.GetTypes())
        // if (t.GetCustomAttribute<ServiceAttribute>(false) is null) continue;
        // Meta.Replace(Meta.Resolve(t));

        throw new NotImplementedException();
    }
}
