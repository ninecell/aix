using Aix.Core.Service;
using Aix.Logging;

namespace Aix.Demo.Services;

// 计数服务: 演示 StateStore 的动态键——按名字一格, 换版后值从字节还原
[Service(Kind = "demo.Counter")]
public sealed class Counter : ServiceBase
{
    // 某个键的计数 +1 (键不存在从 0 起), 顺手把最新值写进日志
    public void Bump(string key)
    {
        var bucket = Store.Of("counters");
        var current = bucket.Get<int>(key);
        bucket.Add(key, current + 1);
        Logger.Info($"counter {key} = {current + 1}");
    }
}
