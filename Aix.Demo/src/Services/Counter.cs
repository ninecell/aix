using Aix.Core;
using Aix.Logging;

namespace Aix.Demo.Services;

// 计数服务: 按名字记录计数, 换版时迁移整个字典
[ServiceDescriptor("demo.Counter")]
public sealed class Counter : Service.Service
{
    private Microsoft.Extensions.Logging.ILogger Log => LoggerFactory.Create($"{Identity}");

    [Stateful(Id = 1)] private Dictionary<string, int> _counters = [];

    // 某个键的计数 +1 (键不存在从 0 起), 顺手把最新值写进日志
    public void Bump(string key)
    {
        var current = _counters.GetValueOrDefault(key);
        _counters[key] = current + 1;
        Log.Info("counter {Key} = {Value}", key, current + 1);
    }
}
