using Aix.Core;
using Aix.Logging;

namespace Aix.Demo.Services;

// 按名称分别计数，并在热更新时保留所有计数。
[ServiceDescriptor("demo.Counter")]
public sealed class Counter : Service.Service
{
    private Microsoft.Extensions.Logging.ILogger Log => LoggerFactory.Create($"{Identity}");

    // 各个名称当前对应的计数。
    [Stateful(Id = 1)] private Dictionary<string, int> _counters = [];

    // 将指定名称的计数加一并记录新值，首次计数从 1 开始。
    // 说明：这是普通方法，不接收服务请求。Agent 声明依赖 Counter 并不会自动调用它。
    public void Bump(string key)
    {
        var current = _counters.GetValueOrDefault(key);
        _counters[key] = current + 1;
        Log.Info("counter {Key} = {Value}", key, current + 1);
    }
}
