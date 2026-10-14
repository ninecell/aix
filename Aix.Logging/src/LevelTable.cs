using System.Collections.Concurrent;

namespace Aix.Logging;

/// <summary>
/// 日志级别表，一个 <see cref="LogFactory"/> 持有一张：保存 [logging.level] 配置进来的级别
/// （全局默认 + 按类别的条目）和运行时改动的条目，回答"某个名字的日志当前按什么级别过滤"；
/// 每个 GatedLogger 拿它当放行依据。运行时改动（<see cref="SetLevel"/>/<see cref="ClearLevel"/>/
/// <see cref="SetDefaultLevel"/>）对下一次日志调用立即生效。
/// 解析规则与配置一致：按点号断开做前缀匹配，最长的条目赢（运行时条目和配置条目同台竞争），都没有就用默认。
/// 判断级别时不加锁——每次改动递增 <see cref="Version"/>，闸门发现版本变了才重新解析一次并缓存。
/// </summary>
internal sealed class LevelTable
{
    // 配置进来的，构造之后不再变
    private readonly Level _configDefault;
    private readonly Dictionary<string, Level> _config;

    // 运行时改动的条目
    private readonly ConcurrentDictionary<string, Level> _runtime = new(StringComparer.Ordinal);

    // 运行时改过的全局默认：-1 表示没改过，其余是 (int)Level
    private int _runtimeDefault = -1;
    private int _version;

    public LevelTable(Level defaultLevel, IReadOnlyDictionary<string, Level> categories)
    {
        _configDefault = defaultLevel;
        _config = new Dictionary<string, Level>(categories, StringComparer.Ordinal);
    }

    /// <summary>条目内容的版本，任何改动都会 +1。</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>名字当前生效的级别。</summary>
    public Level EffectiveLevel(string name)
    {
        // 从最长的候选（全名）开始往短试，每一档先看运行时条目再看配置
        string candidate = name;
        while (true)
        {
            if (_runtime.TryGetValue(candidate, out Level level))
            {
                return level;
            }
            if (_config.TryGetValue(candidate, out level))
            {
                return level;
            }
            int cut = candidate.LastIndexOf('.');
            if (cut <= 0)
            {
                break;
            }
            candidate = candidate[..cut];
        }
        int runtimeDefault = Volatile.Read(ref _runtimeDefault);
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
        if (_runtime.TryRemove(name, out _))
        {
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>改全局默认级别（运行时）。</summary>
    public void SetDefaultLevel(Level level)
    {
        Volatile.Write(ref _runtimeDefault, (int)level);
        Interlocked.Increment(ref _version);
    }
}
