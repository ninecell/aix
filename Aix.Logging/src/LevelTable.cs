using System.Collections.Concurrent;

namespace Aix.Logging;

/// <summary>
/// 日志级别表，每条 <see cref="LogPipeline"/> 持有一张：保存 [logging.level] 配置进来的级别
/// （全局默认 + 按类别的条目）和运行时改动的条目，回答"某个名字的日志当前按什么级别过滤"；
/// 每个 GatedLogger 拿它当放行依据。运行时改动（<see cref="SetLevel"/>/<see cref="ClearLevel"/>/
/// <see cref="SetDefaultLevel"/>）对下一次日志调用立即生效。
/// 解析规则与配置一致：按点号断开做前缀匹配，最长的条目赢（运行时条目和配置条目同台竞争），都没有就用默认。
/// 类别名不分大小写：写 game 也管得到 Game.Lobby，和 Microsoft.Extensions.Logging 按类别匹配配置的规矩一样。
/// 默认级别不能是 None——那等于整个进程一条日志都不写，配置里写和运行时改都直接报错；None 只用在单个类别上。
/// 判断级别时不加锁——每次改动递增 <see cref="Version"/>，闸门发现版本变了才重新解析一次并缓存。
/// </summary>
internal sealed class LevelTable(Level defaultLevel, IReadOnlyDictionary<string, Level> categories)
{
    // 配置进来的，构造之后不再变
    private readonly Level _configDefault = ValidDefault(defaultLevel);
    private readonly Dictionary<string, Level> _config = new(categories, StringComparer.OrdinalIgnoreCase);

    // 运行时改动的条目
    private readonly ConcurrentDictionary<string, Level> _runtime = new(StringComparer.OrdinalIgnoreCase);

    // 运行时改过的全局默认：-1 表示没改过，其余是 (int)Level
    private int _runtimeDefault = -1;
    private int _version;

    /// <summary>条目内容的版本，任何改动都会 +1。</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>名字当前生效的级别。</summary>
    public Level EffectiveLevel(string name)
    {
        // 从最长的候选（全名）开始往短试，每一档先看运行时条目再看配置
        var candidate = name;
        while (true)
        {
            if (_runtime.TryGetValue(candidate, out var level)) return level;
            if (_config.TryGetValue(candidate, out level)) return level;
            var cut = candidate.LastIndexOf('.');
            if (cut <= 0) break;
            candidate = candidate[..cut];
        }

        var runtimeDefault = Volatile.Read(ref _runtimeDefault);
        return runtimeDefault >= 0 ? (Level)runtimeDefault : _configDefault;
    }

    /// <summary>加一条或改一条运行时条目。</summary>
    public void SetLevel(string name, Level level)
    {
        _runtime[name] = level;
        Interlocked.Increment(ref _version);
    }

    /// <summary>删一条运行时条目，回落到配置；没有这条时什么都不发生。</summary>
    public void ClearLevel(string name)
    {
        if (_runtime.TryRemove(name, out _)) Interlocked.Increment(ref _version);
    }

    /// <summary>改全局默认级别（运行时）；只能是 Trace 到 Fatal。</summary>
    public void SetDefaultLevel(Level level)
    {
        Volatile.Write(ref _runtimeDefault, (int)ValidDefault(level));
        Interlocked.Increment(ref _version);
    }

    // 默认级别只能是 Trace 到 Fatal：None 等于整个进程一条日志都不写，多半是配错了；
    // 配置里写个数字（如 "7"）也能读成枚举值，比 None 还大的同样全关，一起拦下
    private static Level ValidDefault(Level level)
    {
        return level is >= Level.Trace and < Level.None
            ? level
            : throw new ArgumentException(
                $"Default log level must be Trace, Debug, Info, Warn, Error or Fatal, but was {level}: " +
                "None (or anything above it) turns off every log in the process. Use None only on specific categories.");
    }
}
